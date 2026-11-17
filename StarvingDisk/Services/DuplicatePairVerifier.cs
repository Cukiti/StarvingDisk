using System.IO;
using System.Security;
using System.Diagnostics;
using StarvingDisk.Models;

namespace StarvingDisk.Services;

public enum DuplicatePairOutcome { Equal, Different, Unavailable, Limited }
public sealed record DuplicatePairVerification(DuplicatePairOutcome Outcome, string Message, DateTime? VerifiedUtc = null);
public enum DuplicatePairPhase { FirstCopy, SecondCopy, Validating }
public readonly record struct DuplicatePairProgress(long BytesRead, long TotalBytes, DuplicatePairPhase Phase);

public interface IDuplicatePairVerifier
{
    Task<DuplicatePairVerification> VerifyAsync(FileItem left, FileItem right, CancellationToken token = default,
        IProgress<DuplicatePairProgress>? progress = null);
}

/// <summary>Fresh full hashes of one selected pair, without publishing into the scan or its cleanup decisions.</summary>
public sealed class DuplicatePairVerifier : IDuplicatePairVerifier
{
    public const long MaximumPairBytes = 2L * 1024 * 1024 * 1024;
    public static readonly TimeSpan ReadingBudget = TimeSpan.FromSeconds(30);
    private readonly VerifiedFileHasher _hasher = new();

    public Task<DuplicatePairVerification> VerifyAsync(FileItem left, FileItem right, CancellationToken token = default,
        IProgress<DuplicatePairProgress>? progress = null) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        if (left.SizeBytes <= 0 || right.SizeBytes <= 0 ||
            string.Equals(Path.GetFullPath(left.FullPath), Path.GetFullPath(right.FullPath), StringComparison.OrdinalIgnoreCase))
            return new DuplicatePairVerification(DuplicatePairOutcome.Unavailable, "Elige dos archivos distintos del grupo para verificar.");
        if (left.SizeBytes > MaximumPairBytes || right.SizeBytes > MaximumPairBytes - left.SizeBytes)
            return new(DuplicatePairOutcome.Limited, "Esta comprobación admite hasta 2 GiB sumando ambas copias. No se ha verificado la igualdad.");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(ReadingBudget);
        try
        {
            var protection = new ProtectionService();
            foreach (var file in new[] { left, right })
                if (protection.GetPathProtectionReason(file.FullPath) is { } reason)
                    throw new FileVerificationException(DuplicateIssueKind.Protected, reason);
            // Keep both copies shared for reading only across both hashes and final validation.
            using var leftLease = File.Open(left.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            budget.Token.ThrowIfCancellationRequested();
            using var rightLease = File.Open(right.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var total = left.SizeBytes + right.SizeBytes;
            var clock = Stopwatch.StartNew();
            var lastReport = TimeSpan.MinValue;
            void Report(long read, DuplicatePairPhase phase, bool force = false)
            {
                if (progress is null) return;
                var now = clock.Elapsed;
                if (!force && now - lastReport < TimeSpan.FromMilliseconds(100)) return;
                lastReport = now;
                progress.Report(new(read, total, phase));
            }
            Report(0, DuplicatePairPhase.FirstCopy, true);
            var first = await _hasher.HashAsync(left, budget.Token,
                new ReadProgress(read => Report(read, DuplicatePairPhase.FirstCopy, read == left.SizeBytes))).ConfigureAwait(false);
            Report(left.SizeBytes, DuplicatePairPhase.SecondCopy, true);
            var second = await _hasher.HashAsync(right, budget.Token,
                new ReadProgress(read => Report(left.SizeBytes + read, DuplicatePairPhase.SecondCopy, read == right.SizeBytes))).ConfigureAwait(false);
            Report(total, DuplicatePairPhase.Validating, true);
            budget.Token.ThrowIfCancellationRequested();
            _hasher.Validate(left, first);
            _hasher.Validate(right, second);
            budget.Token.ThrowIfCancellationRequested();
            if (first.Identity == second.Identity)
                return new(DuplicatePairOutcome.Unavailable, "Las rutas comparten identidad; no se han confirmado dos copias independientes.");
            var equal = string.Equals(first.Hash, second.Hash, StringComparison.Ordinal);
            return new(equal ? DuplicatePairOutcome.Equal : DuplicatePairOutcome.Different,
                equal ? "Las dos copias coinciden en esta nueva lectura. Pueden cambiar después; revisa qué copia conservar."
                    : "Las dos copias no coinciden en esta lectura. Vuelve a analizar la carpeta antes de preparar cambios.", DateTime.UtcNow);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(DuplicatePairOutcome.Limited, "Se agotó el presupuesto de lectura de 30 segundos. No se ha verificado la igualdad.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            token.ThrowIfCancellationRequested();
            return new(DuplicatePairOutcome.Unavailable, ex is FileVerificationException
                ? ex.Message : "No se pudieron verificar ambas copias. Pueden estar bloqueadas, haber desaparecido o no ser accesibles. Vuelve a analizar.");
        }
    }, token);

    private sealed class ReadProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
