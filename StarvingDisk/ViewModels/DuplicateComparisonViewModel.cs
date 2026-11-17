using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class DuplicateComparisonViewModel : ObservableObject, IDisposable
{
    private readonly IFilePreviewService _service;
    private readonly bool _ownsService;
    private bool _started, _disposed;
    private readonly IDuplicatePairVerifier _pairVerifier;
    private CancellationTokenSource? _verificationCts;
    private int _verificationVersion;
    [ObservableProperty] private bool _isVerifying;
    [ObservableProperty] private DuplicatePairVerification? _verificationResult;
    [ObservableProperty] private DuplicatePairProgress? _verificationProgress;
    public bool VerificationProgressIndeterminate => VerificationProgress is null;
    public double VerificationProgressPercent => VerificationProgress is { TotalBytes: > 0 } p
        ? 100d * p.BytesRead / p.TotalBytes : 0;
    public string VerificationProgressText => VerificationProgress is not { } p ? "Preparando la lectura…"
        : $"{(p.Phase == DuplicatePairPhase.Validating ? "Lectura completa · validando identidad y metadatos" : p.Phase == DuplicatePairPhase.FirstCopy ? "Leyendo primera copia" : "Leyendo segunda copia")} · " +
          $"{ClassificationService.FormatBytes(p.BytesRead)} de {ClassificationService.FormatBytes(p.TotalBytes)} ({VerificationProgressPercent:0} %)";

    partial void OnVerificationProgressChanged(DuplicatePairProgress? value)
    {
        OnPropertyChanged(nameof(VerificationProgressIndeterminate));
        OnPropertyChanged(nameof(VerificationProgressPercent));
        OnPropertyChanged(nameof(VerificationProgressText));
    }
    [ObservableProperty] private string _verificationStatus = "Sin nueva verificación de estas dos copias.";
    public IReadOnlyList<FileItemViewModel> Files { get; }
    public IReadOnlyList<FileItemViewModel> RightChoices => Files.Where(f => !ReferenceEquals(f, LeftFile)).ToArray();
    public FilePreviewViewModel LeftPreview { get; }
    public FilePreviewViewModel RightPreview { get; }
    [ObservableProperty] private FileItemViewModel? _leftFile;
    [ObservableProperty] private FileItemViewModel? _rightFile;
    public string Summary { get; }
    public string EvidenceText => "Coincidencia del último análisis. Verificar de nuevo comprueba solo las dos copias elegidas y no elige qué conservar ni autoriza eliminarlas.";

    partial void OnIsVerifyingChanged(bool value)
    {
        VerifyPairCommand.NotifyCanExecuteChanged();
        CancelPairVerificationCommand.NotifyCanExecuteChanged();
    }
    private bool CanVerifyPair() => !_disposed && !IsVerifying && LeftFile is not null && RightFile is not null &&
        !ReferenceEquals(LeftFile, RightFile) && Files.Contains(LeftFile) && Files.Contains(RightFile);
    private bool CanCancelPairVerification() => !_disposed && IsVerifying && _verificationCts is { IsCancellationRequested: false };

    [RelayCommand(CanExecute = nameof(CanVerifyPair))]
    private async Task VerifyPairAsync()
    {
        if (!CanVerifyPair()) return;
        var left = LeftFile!; var right = RightFile!;
        var version = _verificationVersion;
        using var pending = new CancellationTokenSource();
        _verificationCts = pending;
        VerificationResult = null;
        VerificationProgress = null;
        IsVerifying = true;
        VerificationStatus = "Leyendo completas las dos copias… Puedes cancelar. Límite: 2 GiB entre ambas y presupuesto de 30 segundos.";
        try
        {
            var progress = new Progress<DuplicatePairProgress>(value =>
            {
                if (_disposed || version != _verificationVersion || !ReferenceEquals(_verificationCts, pending) ||
                    pending.IsCancellationRequested || !IsVerifying || value.TotalBytes <= 0 || value.TotalBytes > DuplicatePairVerifier.MaximumPairBytes ||
                    value.BytesRead < 0 || value.BytesRead > value.TotalBytes ||
                    (VerificationProgress is { } previous && (value.TotalBytes != previous.TotalBytes || value.BytesRead < previous.BytesRead))) return;
                VerificationProgress = value;
            });
            var result = await _pairVerifier.VerifyAsync(left.Model, right.Model, pending.Token, progress);
            pending.Token.ThrowIfCancellationRequested();
            if (!_disposed && version == _verificationVersion && ReferenceEquals(left, LeftFile) && ReferenceEquals(right, RightFile))
            {
                VerificationResult = result;
                VerificationStatus = result.Message + (result.VerifiedUtc is { } at ? $" · {at.ToLocalTime():HH:mm:ss}" : "");
                if (_started && result.Outcome != DuplicatePairOutcome.Limited)
                {
                    LeftPreview.ReloadCommand.Execute(null);
                    RightPreview.ReloadCommand.Execute(null);
                }
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
            if (!_disposed && version == _verificationVersion)
                VerificationStatus = "Verificación cancelada. No se ha confirmado la igualdad; puedes volver a intentarlo.";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            if (!_disposed && version == _verificationVersion)
                VerificationStatus = "No se pudo completar la verificación. Vuelve a analizar y revisa la disponibilidad de ambas copias.";
        }
        finally
        {
            if (ReferenceEquals(_verificationCts, pending)) _verificationCts = null;
            IsVerifying = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelPairVerification))]
    private void CancelPairVerification()
    {
        if (!CanCancelPairVerification()) return;
        _verificationCts!.Cancel();
        VerificationStatus = "Cancelando la verificación…";
        CancelPairVerificationCommand.NotifyCanExecuteChanged();
    }

    private void InvalidatePairVerification()
    {
        _verificationVersion++;
        _verificationCts?.Cancel();
        VerificationResult = null;
        VerificationProgress = null;
        VerificationStatus = "Selección cambiada. Verifica de nuevo estas dos copias.";
        VerifyPairCommand.NotifyCanExecuteChanged();
        CancelPairVerificationCommand.NotifyCanExecuteChanged();
    }

    public static bool HasGroupEvidence(FileItemViewModel? file) => file?.Model is { SizeBytes: > 0, Hash: { Length: 64 } hash } model &&
        hash.All(Uri.IsHexDigit) && model.StorageInfo?.LinkCount is not > 1 &&
        (string.Equals(model.DuplicateGroupId, hash, StringComparison.OrdinalIgnoreCase) || HasExternalEvidence(model, hash));

    private static bool HasExternalEvidence(FileItem file, string hash) => file.ExternalDuplicate is { } reference &&
        string.Equals(file.DuplicateGroupId, "cross-" + hash, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(reference.Hash, hash, StringComparison.OrdinalIgnoreCase) && reference.Bytes == file.SizeBytes &&
        string.Equals(reference.SourcePath, file.FullPath, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(reference.CopyPath, file.FullPath, StringComparison.OrdinalIgnoreCase) &&
        System.IO.Path.IsPathFullyQualified(reference.CopyPath) && reference.CopyIdentity != reference.SourceIdentity &&
        (file.StorageInfo?.Identity is not { } sourceId || sourceId == reference.SourceIdentity);

    public static IReadOnlyList<FileItemViewModel> FindGroup(IEnumerable<FileItemViewModel> source, FileItemViewModel anchor)
    {
        var inventory = source.ToArray();
        if (!inventory.Contains(anchor) || !HasGroupEvidence(anchor)) return [];
        if (HasExternalEvidence(anchor.Model, anchor.Model.Hash!))
            return [anchor, new FileItemViewModel(anchor.Model.ExternalDuplicate!.CreateComparisonItem())];
        var identities = new HashSet<FileIdentity>();
        return inventory.Where(f => HasGroupEvidence(f) && f.SizeBytes == anchor.SizeBytes &&
                string.Equals(f.Model.Hash, anchor.Model.Hash, StringComparison.OrdinalIgnoreCase))
            .Prepend(anchor).DistinctBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
            .Where(f => f.Model.StorageInfo?.Identity is not { } id || identities.Add(id)).ToArray();
    }
    public DuplicateComparisonViewModel(IEnumerable<FileItemViewModel> source, FileItemViewModel anchor, IFilePreviewService? service = null,
        IDuplicatePairVerifier? pairVerifier = null)
    {
        var group = FindGroup(source, anchor);
        if (group.Count < 2) throw new ArgumentException("Se necesitan dos copias del mismo grupo verificado.", nameof(source));
        Files = group.Take(200).ToArray();
        Summary = HasExternalEvidence(anchor.Model, anchor.Model.Hash!)
            ? "Pareja verificada del análisis · incluye una referencia externa · solo lectura"
            : group.Count > Files.Count ? $"Mostrando {Files.Count} de {group.Count} copias del análisis" : $"{Files.Count} copias del mismo grupo · solo lectura";
        _service = service ?? new FilePreviewService(); _ownsService = service is null;
        _pairVerifier = pairVerifier ?? new DuplicatePairVerifier();
        LeftPreview = new(_service); RightPreview = new(_service);
        _leftFile = Files[0]; _rightFile = Files[1];
    }
    public void Start()
    {
        if (_disposed || _started) return;
        _started = true;
        LeftPreview.Select(LeftFile?.Model); RightPreview.Select(RightFile?.Model);
    }
    partial void OnLeftFileChanged(FileItemViewModel? value)
    {
        if (_disposed) return;
        InvalidatePairVerification();
        if (value is not null && !Files.Contains(value)) { LeftFile = null; return; }
        OnPropertyChanged(nameof(RightChoices));
        if (RightFile is null || ReferenceEquals(value, RightFile)) RightFile = RightChoices.FirstOrDefault();
        if (_started) LeftPreview.Select(value?.Model);
    }
    partial void OnRightFileChanged(FileItemViewModel? value)
    {
        if (_disposed) return;
        InvalidatePairVerification();
        if (value is not null && (!Files.Contains(value) || ReferenceEquals(value, LeftFile))) { RightFile = null; return; }
        if (_started) RightPreview.Select(value?.Model);
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        InvalidatePairVerification();
        LeftPreview.Dispose(); RightPreview.Dispose();
        if (_ownsService && _service is IDisposable disposable) disposable.Dispose();
    }
}
