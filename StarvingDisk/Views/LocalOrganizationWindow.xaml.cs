using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using StarvingDisk.Services;

namespace StarvingDisk.Views;

public partial class LocalOrganizationWindow : Window
{
    private readonly string _root;
    private readonly OrganizationCandidate[] _files;
    private CancellationTokenSource? _request;
    private LocalModelServer? _server;
    internal IReadOnlyList<OrganizationProposal> SelectedProposals { get; private set; } = [];

    internal LocalOrganizationWindow(string root, OrganizationCandidate[] files, int skipped)
    {
        InitializeComponent();
        _root = root;
        _files = files;
        Files.ItemsSource = files;
        Scope.Text = $"En la consulta: {files.Length} · Excluidos: {skipped}.";
        Closed += (_, _) =>
        {
            _request?.Cancel();
            _server?.Dispose();
        };
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_request is not null) return;
        Proposals.ItemsSource = null;
        var server = _server;
        var port = server?.Port ?? 0;
        if (server is null && (!int.TryParse(Port.Text, out port) || port is < 1 or > 65535))
        {
            Status.Text = "Indica un puerto válido entre 1 y 65535.";
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        UpdateControls();
        Status.Text = "Generando el plan. Puedes cerrar esta ventana para cancelar.";
        try
        {
            server?.EnsureListening();
            var proposals = await LocalOrganizationPlanner.ProposeAsync(_root, _files, port, request.Token, server?.ApiKey);
            if (request.IsCancellationRequested) return;
            Proposals.ItemsSource = proposals;
            Inventory.IsExpanded = proposals.Count == 0;
            Status.Text = proposals.Count == 0 ? "El motor local no sugirió cambios."
                : $"{proposals.Count} destinos propuestos · {_files.Length - proposals.Count} archivos sin propuesta.";
        }
        catch (OperationCanceledException)
        {
            if (!request.IsCancellationRequested) Status.Text = "El motor local excedió el tiempo de espera.";
        }
        catch (HttpRequestException)
        {
            Status.Text = "No se obtuvo respuesta del motor local. Revisa que llama-server esté activo y comprueba el puerto.";
        }
        catch (InvalidDataException ex)
        {
            Status.Text = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        { Status.Text = FileActionErrors.Describe(ex); }
        catch (JsonException)
        {
            Status.Text = "El motor local devolvió un plan ilegible.";
        }
        finally
        {
            _request = null;
            if (!request.IsCancellationRequested) UpdateControls();
        }
    }

    private async void Configure_Click(object sender, RoutedEventArgs e)
    {
        if (_request is not null) return;
        if (_server is not null)
        {
            _server.Dispose();
            _server = null;
            Status.Text = "Motor local detenido. Puedes elegir otro modelo o conectar un servidor por puerto.";
            UpdateControls();
            return;
        }

        var executable = new Microsoft.Win32.OpenFileDialog { Title = "Elige un llama-server.exe de confianza", Filter = "llama-server.exe|llama-server.exe", CheckFileExists = true };
        if (executable.ShowDialog(this) != true) return;
        var model = new Microsoft.Win32.OpenFileDialog { Title = "Elige el modelo GGUF local", Filter = "Modelo GGUF (*.gguf)|*.gguf", CheckFileExists = true };
        if (model.ShowDialog(this) != true) return;
        using var request = new CancellationTokenSource();
        _request = request;
        Proposals.ItemsSource = null;
        UpdateControls();
        Status.Text = "Cargando el modelo. Puedes cerrar esta ventana para cancelar.";
        try
        {
            var server = await Task.Run(() => LocalModelServer.StartAsync(executable.FileName, model.FileName, request.Token));
            if (request.IsCancellationRequested) { server.Dispose(); return; }
            _server = server;
            Status.Text = "Modelo listo. Pulsa Generar propuesta para consultar la selección.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
        { Status.Text = FileActionErrors.Describe(ex); }
        finally
        {
            _request = null;
            if (!request.IsCancellationRequested) UpdateControls();
        }
    }

    private void UpdateControls()
    {
        Generate.IsEnabled = _request is null;
        Port.IsEnabled = _request is null && _server is null;
        Configure.IsEnabled = _request is null;
        Configure.Content = _server is null ? "Elegir motor y modelo…" : "Detener motor local";
        Review.IsEnabled = _request is null && Proposals.SelectedItems.Count > 0;
    }

    private void Proposals_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        Review.IsEnabled = _request is null && Proposals.SelectedItems.Count > 0;

    private void Review_Click(object sender, RoutedEventArgs e)
    {
        if (_request is not null || Proposals.SelectedItems.Count == 0) return;
        SelectedProposals = Proposals.SelectedItems.Cast<OrganizationProposal>().ToArray();
        DialogResult = true;
    }
}
