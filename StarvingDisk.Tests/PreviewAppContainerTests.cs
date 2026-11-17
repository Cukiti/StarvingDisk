using System.Diagnostics;
using System.IO;
using StarvingDisk.Services;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class PreviewAppContainerTests
{
    [Fact]
    public async Task ContainerStagesDeclaredCodeWithoutAdjacentPrivateFilesAndRemovesOwnedResources()
    {
        var privateFile = Path.Combine(AppContext.BaseDirectory, "preview-private-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(privateFile, "Contenido desechable que no debe entrar en el contenedor.");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var sandbox = await PreviewAppContainer.CreateAsync(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe"), timeout.Token);
            var staging = sandbox.DirectoryPath;
            var code = sandbox.CodeDirectory;
            var profile = sandbox.ProfilePath;
            try
            {
                Assert.True(File.Exists(sandbox.Executable));
                Assert.True(File.Exists(Path.Combine(code, "StarvingDisk.dll")));
                Assert.False(File.Exists(Path.Combine(code, Path.GetFileName(privateFile))));
                Assert.False(File.Exists(Path.Combine(code, "StarvingDisk.Tests.dll")));
                Assert.NotEqual(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), staging);
            }
            finally { sandbox.Dispose(); }
            Assert.False(Directory.Exists(staging));
            Assert.False(Directory.Exists(profile));
            Assert.True(Directory.Exists(code)); // Immutable process snapshot survives this image.
            Assert.Equal("Contenido desechable que no debe entrar en el contenedor.", File.ReadAllText(privateFile));
        }
        finally { File.Delete(privateFile); }
    }

    [Fact]
    public async Task ReusesOnlyCodeWhileProfilesAndScratchRemainSeparate()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var first = await PreviewAppContainer.CreateAsync(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe"), timeout.Token);
        using var second = await PreviewAppContainer.CreateAsync(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe"), timeout.Token);
        Assert.Equal(first.Executable, second.Executable);
        Assert.NotEqual(first.Sid, second.Sid);
        Assert.NotEqual(first.ProfilePath, second.ProfilePath);
        Assert.NotEqual(first.DirectoryPath, second.DirectoryPath);
        var privateScratch = Path.Combine(first.ProfilePath, "cache-isolation-test.txt");
        File.WriteAllText(privateScratch, "estado desechable de una imagen");
        Assert.False(File.Exists(Path.Combine(second.ProfilePath, "cache-isolation-test.txt")));
        first.Dispose();
        Assert.False(Directory.Exists(first.ProfilePath));
        Assert.True(File.Exists(second.Executable));
        Assert.True(Directory.Exists(second.ProfilePath));
    }

    [Fact]
    public async Task DecoderRejectsDirectLaunchOutsideAnAppContainer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var job = new PreviewProcessJob();
        using var process = new Process { StartInfo = PreviewWorkerProcess.CreateStartInfo(Path.Combine(AppContext.BaseDirectory, "StarvingDisk.exe")) };
        process.StartInfo.ArgumentList.Add("--preview-worker");
        process.Start();
        try
        {
            job.Assign(process.Handle);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(timeout.Token));
            Assert.Equal(2, process.ExitCode);
            Assert.Empty(await output);
            Assert.Empty(await errors);
        }
        finally { job.Dispose(); if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1)); }
    }
}
