using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarvingDisk.Models;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class FilePreviewViewModel : ObservableObject, IDisposable
{
    private readonly IFilePreviewService _service;
    private readonly TimeSpan _delay;
    private CancellationTokenSource? _pending;
    private FileItem? _file;
    private long _version;
    private bool _disposed;
    [ObservableProperty] private FilePreviewResult? _result;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _status = "Selecciona un archivo para inspeccionar su contenido compatible.";
    public bool HasText => Result?.Kind == FilePreviewKind.Text;
    public bool HasImage => Result?.Kind == FilePreviewKind.Image;
    public Task PendingLoad { get; private set; } = Task.CompletedTask;
    public FilePreviewViewModel(IFilePreviewService service, TimeSpan? delay = null)
    { _service = service; _delay = delay ?? TimeSpan.FromMilliseconds(180); }
    partial void OnResultChanged(FilePreviewResult? value)
    { OnPropertyChanged(nameof(HasText)); OnPropertyChanged(nameof(HasImage)); }
    public void Select(FileItem? file)
    {
        if (_disposed) return;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
        var version = ++_version;
        _file = file;
        Result = null;
        IsLoading = file is not null;
        Status = file is null ? "Selecciona un archivo para inspeccionar su contenido compatible." : "Preparando vista previa…";
        if (file is null) { PendingLoad = Task.CompletedTask; return; }
        _pending = new CancellationTokenSource();
        PendingLoad = LoadAsync(file, version, _pending.Token);
    }
    private async Task LoadAsync(FileItem file, long version, CancellationToken token)
    {
        try
        {
            if (_delay > TimeSpan.Zero) await Task.Delay(_delay, token);
            var result = await _service.LoadAsync(file, token);
            if (_disposed || token.IsCancellationRequested || version != _version) return;
            Result = result;
            Status = result.Status;
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        { if (!_disposed && version == _version) Status = "No se pudo preparar la vista previa. No se ha modificado el archivo."; }
        finally { if (!_disposed && version == _version) IsLoading = false; }
    }
    [RelayCommand]
    private void Reload() => Select(_file);
    public void Dispose()
    {
        if (_disposed) return;
        Select(null);
        _disposed = true;
        _pending?.Dispose();
    }
}
