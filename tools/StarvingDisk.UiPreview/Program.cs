using System.IO;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using StarvingDisk;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "--fatal-failure-probe" or "--fatal-failure-child")
        {
            FatalFailureProcessProbe.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] is "--resource-limit-probe" or "--resource-limit-child")
        {
            ResourceLimitProbe.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] is "--container-recovery-probe" or "--container-recovery-child")
        {
            ContainerRecoveryProcessProbe.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] is "--appcontainer-probe" or "--appcontainer-probe-child" or "--appcontainer-probe-control")
        {
            AppContainerProbe.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] is "--security-probe" or "--security-probe-child")
        {
            SecurityProcessProbe.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] == "--published-preview-probe")
        {
            PublishedPreviewProbe.Run(args);
            return;
        }
        if (args.Length > 0 && args[0] == "--installed-preview-probe")
        {
            try { InstalledPreviewProbe.Run(args); }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Installed package verification failed: {error.GetType().Name} (0x{error.HResult:X8}).");
                Environment.ExitCode = 2;
            }
            return;
        }
        if (args.Length > 0 && args[0] == "--journal-probe")
        {
            JournalProcessProbe.Run(args);
            return; // Console-only service probe: never construct Application or Window.
        }
        var verify = args.Contains("--verify", StringComparer.OrdinalIgnoreCase);
        // Verification always renders offscreen, even when --render was omitted.
        var render = verify || args.Contains("--render", StringComparer.OrdinalIgnoreCase);
        // Preview de la interfaz real con datos sintéticos y sin iniciar bandeja, sondeo o integraciones.
        var previewRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "preview-data"));
        var root = Path.Combine(previewRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var bindingLog = new TextWriterTraceListener(Path.Combine(previewRoot, "bindings.log"));
        using var bindingMessages = new StringWriter();
        using var bindingCheck = new TextWriterTraceListener(bindingMessages);
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(bindingLog);
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(bindingCheck);
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        Trace.AutoFlush = true;
        bindingLog.WriteLine("StarvingDisk UI preview: binding warnings and errors follow.");
        bindingLog.Flush();
        try
        {
            var input = Path.Combine(root, "entrada");
            Directory.CreateDirectory(input);
            var previewFolder = Path.Combine(input, "Starving Preview");
            Directory.CreateDirectory(previewFolder);
            File.WriteAllText(Path.Combine(previewFolder, "Notas.txt"), "Starving Preview\n\nTexto real de solo lectura.\nCálculo: revisar el capítulo 3.\nFamilia: organizar fotografías.\n\nNo se ejecutan scripts ni enlaces.");
            var pixels = new byte[320 * 180 * 4];
            for (var y = 0; y < 180; y++)
                for (var x = 0; x < 320; x++)
                {
                    var p = (y * 320 + x) * 4;
                    pixels[p] = (byte)(70 + y / 2); pixels[p + 1] = (byte)(80 + x / 3);
                    pixels[p + 2] = (byte)(210 - y / 2); pixels[p + 3] = 255;
                }
            var sampleEncoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            sampleEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(
                System.Windows.Media.Imaging.BitmapSource.Create(320, 180, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, 320 * 4)));
            using (var sampleStream = File.Create(Path.Combine(previewFolder, "Colores.png"))) sampleEncoder.Save(sampleStream);
            var source = Path.Combine(input, "Apuntes de cálculo.pdf");
            File.WriteAllText(source, "Archivo sintético para comprobar la interfaz.");
            File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddDays(-90));
            foreach (var name in new[] { "Fotos familiares.png", "Video del canal.mp4", "Material de clase.zip" })
            {
                var sample = Path.Combine(input, name);
                File.WriteAllText(sample, "Metadatos de prueba: no es un archivo multimedia real.");
                File.SetLastWriteTimeUtc(sample, DateTime.UtcNow.AddDays(-90));
            }
            foreach (var sample in new[] { ("Familia/Fotos/Vacaciones.png", 5_000_000L), ("Canal/Videos/Edicion.mp4", 14_000_000L), ("Universidad/Calculo/Clase.pdf", 2_000_000L), ("Familia/Notas vacias.txt", 0L) })
            {
                var path = Path.Combine(input, sample.Item1);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var stream = File.Create(path)) stream.SetLength(sample.Item2);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-90));
            }
            var settings = new SettingsStore(Path.Combine(root, "settings.json"));
            settings.Save(new AppSettings { ProtectRecentDays = 0, DetectInstalledSoftware = false,
                DetectCrossFolderDuplicates = false, EnableOcrHints = false, BackgroundProbeEnabled = false });
            var projects = new ProjectStore(Path.Combine(root, "projects.json"));
            var project = projects.Create("Cálculo 2026", ProjectKind.Universidad, Path.Combine(root, "organizados"));
            projects.Assign([source], project.Id);
            var preferences = new FilePreferenceStore(Path.Combine(root, "preferences.json"));
            var actions = new FileActionService(settings, preferences, projects);
            var history = new HistoryStore(Path.Combine(root, "history.json"));
            var impact = new ImpactPreviewService();
            var organizer = new DocumentOrganizerService();
            var activityMonitor = new FolderActivityMonitor();
            var scan = new ScanViewModel(new FileScanService(), new ClassificationService(), new DuplicateDetectionService(),
                new CrossFolderDuplicateService(), new InstalledSoftwareService(), new LocalOcrService(), new ProtectionService(), settings, preferences, projects,
                activityMonitor: activityMonitor);
            var plans = new ProjectPlanService(actions, projects, Path.Combine(root, "planes"));
            ImpactPreview? reviewedManualTrash = null;
            var vm = new MainViewModel(settings, new ReminderService(settings), new SettingsViewModel(settings), scan,
                new ActionViewModel(actions, impact, organizer, history, confirmSelectedTrash: verify ? preview => { reviewedManualTrash = preview; return false; } : null), impact, organizer, history, actions, preferences, projects,
                plans, windowsFolders: new PreviewWindowsFolders(root));
            var app = new App(new ServiceCollection().AddSingleton(vm).BuildServiceProvider(), initializeRuntime: false);
            app.InitializeComponent();
            scan.SelectFolder(input);
            scan.IncludeSubfolders = true;
            var result = new FileScanService().ScanAsync(input, scanOptions: new ScanOptions { IncludeSubfolders = true }).GetAwaiter().GetResult();
            var files = result.Files.ToList();
            new ClassificationService().Classify(files);
            ProjectStore.Apply(files, projects.Load());
            scan.LastResult = result;
            vm.Receive(new ScanCompletedMessage(files, result));
            CompleteUiTask(() => vm.ChangesVM.PendingLoad, app);
            plans.Build(project, files);
            vm.ProjectsVM.RefreshSavedPlans();
            if (args.Contains("--overview"))
            {
                scan.Volumes.Add(new StorageVolumeViewModel(new StorageVolume("C:\\", DriveType.Fixed,
                    "Windows · datos sintéticos", 512_000_000_000, 100_000_000_000, 95_000_000_000, null)));
                scan.Volumes.Add(new StorageVolumeViewModel(new StorageVolume("D:\\", DriveType.Removable,
                    "Archivo · datos sintéticos", 1_000_000_000_000, 700_000_000_000, 700_000_000_000, null)));
                scan.Volumes.Add(new StorageVolumeViewModel(new StorageVolume("E:\\", DriveType.Removable,
                    "", null, null, null, "Unidad no disponible. Conéctala y actualiza.")));
                scan.DriveStatus = "Datos sintéticos para comprobar el diseño · no son mediciones del equipo";
            }
            vm.ActiveSection = args.Contains("--overview") ? "Overview" : args.Contains("--review") ? "AutoClean" : "DiskMap";
            if (args.Contains("--review")) vm.FileSort = FileSort.Largest;
            var window = new MainWindow(false);
            if (args.Contains("--review"))
            {
                var duplicateReport = new DuplicateDetectionReport();
                duplicateReport.AddIssue(Path.Combine(input, "Ejemplo bloqueado.txt"), DuplicateIssueKind.Unreadable,
                    "Datos sintéticos: archivo bloqueado, omitido de la verificación de duplicados.");
                scan.DuplicateReport = duplicateReport;
                ((System.Windows.Controls.Expander)window.FindName("DuplicateDiagnostics")).IsExpanded = true;
            }
            if (render)
            {
                // Render the real WPF controls offscreen, without taking focus from the user's apps.
                var output = Path.GetFullPath(Path.Combine(previewRoot, "..", "..", "arte", "previews"));
                Directory.CreateDirectory(output);
                var content = (System.Windows.FrameworkElement)window.Content;
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    content.Measure(new System.Windows.Size(1140, 740));
                    content.Arrange(new System.Windows.Rect(0, 0, 1140, 740));
                    content.UpdateLayout();
                    app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1140, 740, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var background = new System.Windows.Media.DrawingVisual();
                    using (var drawing = background.RenderOpen())
                        drawing.DrawRectangle((System.Windows.Media.Brush)app.Resources["BgBrush"], null, new System.Windows.Rect(0, 0, 1140, 740));
                    bitmap.Render(background);
                    bitmap.Render(content);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(output, $"{(args.Contains("--overview") ? "overview" : args.Contains("--review") ? "review" : "map")}-{theme.ToString().ToLowerInvariant()}.png"));
                    encoder.Save(file);
                }
                if (args.Contains("--overview"))
                {
                    var details = (System.Windows.FrameworkElement)window.FindName("OverviewDetails");
                    var folders = (System.Windows.Controls.Expander)window.FindName("FolderSpaceDetails");
                    var coverage = (System.Windows.Controls.Expander)window.FindName("ScanCoverageDetails");
                    var originalParent = (System.Windows.Controls.Panel)details.Parent;
                    var originalIndex = originalParent.Children.IndexOf(details);
                    foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                    {
                        vm.SettingsVM.Theme = theme;
                        // Temporarily detach the actual controls from the overview's ScrollViewer clipping.
                        originalParent.Children.Remove(details);
                        var carrier = new System.Windows.Controls.ContentControl
                        {
                            Content = details, DataContext = vm,
                            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                            VerticalContentAlignment = System.Windows.VerticalAlignment.Top
                        };
                        carrier.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextBrush");
                        foreach (var state in new[] { "collapsed", "folders", "coverage", "empty" })
                        {
                            var savedFolders = scan.LargestFolders.ToArray();
                            if (state == "empty") scan.LargestFolders.Clear();
                            folders.ApplyTemplate(); coverage.ApplyTemplate();
                            // Exercise the actual keyboard/click toggle binding without sending OS input.
                            var foldersToggle = (System.Windows.Controls.Primitives.ToggleButton)folders.Template.FindName("HeaderSite", folders);
                            var coverageToggle = (System.Windows.Controls.Primitives.ToggleButton)coverage.Template.FindName("HeaderSite", coverage);
                            foldersToggle.IsChecked = state is "folders" or "empty";
                            coverageToggle.IsChecked = state == "coverage";
                            carrier.Measure(new System.Windows.Size(860, double.PositiveInfinity));
                            var captureHeight = Math.Clamp((int)Math.Ceiling(carrier.DesiredSize.Height), 180, 4000);
                            RenderHistory(carrier, app, Path.Combine(output, $"overview-details-{state}-{theme.ToString().ToLowerInvariant()}.png"), 860, captureHeight);
                            if (folders.IsExpanded != (state is "folders" or "empty") || coverage.IsExpanded != (state == "coverage"))
                                throw new InvalidOperationException("El desplegable no sincronizó su estado.");
                            foreach (var expander in new[] { folders, coverage })
                            {
                                var site = (System.Windows.FrameworkElement)expander.Template.FindName("ContentSite", expander);
                                if ((site.Visibility == System.Windows.Visibility.Visible) != expander.IsExpanded)
                                    throw new InvalidOperationException("El contenido del desplegable no respeta su estado.");
                            }
                            if (state == "folders")
                            {
                                var bar = FindVisual<System.Windows.Controls.ProgressBar>(folders)!;
                                var indicator = (System.Windows.FrameworkElement)bar.Template.FindName("PART_Indicator", bar);
                                if (indicator.ActualWidth <= 0 || indicator.ActualHeight <= 0)
                                    throw new InvalidOperationException("La barra de carpeta no muestra su proporción.");
                            }
                            if (state == "empty")
                            {
                                if (((System.Windows.FrameworkElement)window.FindName("FoldersEmptyState")).Visibility != System.Windows.Visibility.Visible)
                                    throw new InvalidOperationException("El desplegable vacío no ofrece una explicación.");
                                foreach (var item in savedFolders) scan.LargestFolders.Add(item);
                            }
                        }
                        folders.IsExpanded = false; coverage.IsExpanded = false;
                        carrier.Content = null;
                        originalParent.Children.Insert(originalIndex, details);
                    }
                    folders.IsExpanded = false; coverage.IsExpanded = false;
                }
                vm.ActiveSection = "DiskMap";
                vm.MapVM.ActivateCommand.Execute(vm.MapVM.Nodes.Single(n => n.FullPath == previewFolder));
                foreach (var sample in new[] { ("Colores.png", "image", FilePreviewKind.Image), ("Notas.txt", "text", FilePreviewKind.Text) })
                {
                    CompleteUiTask(() =>
                    {
                        vm.MapVM.ActivateCommand.Execute(vm.MapVM.Nodes.Single(n => n.Name == sample.Item1));
                        return vm.MapVM.Preview.PendingLoad;
                    }, app);
                    if (vm.MapVM.Preview.Result?.Kind != sample.Item3)
                        throw new InvalidOperationException("Falló la vista previa real: " + vm.MapVM.Preview.Status);
                    foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                    {
                        vm.SettingsVM.Theme = theme;
                        RenderHistory(content, app, Path.Combine(output, $"preview-{sample.Item2}-{theme.ToString().ToLowerInvariant()}.png"), 1140, 740);
                    }
                }
                var mapControl = FindVisual<StarvingDisk.Views.DiskMapControl>(content)
                    ?? throw new InvalidOperationException("No se encontró el mapa real.");
                var tile = mapControl.Children.OfType<System.Windows.Controls.Button>()
                    .Single(b => b.DataContext is DiskMapNode n && n.Name == "Colores.png");
                var tip = (System.Windows.Controls.ToolTip)tile.ToolTip;
                if (tip.Content is not System.Windows.Controls.TextBlock)
                    throw new InvalidOperationException("El hover cargó contenido anticipadamente.");
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    CompleteUiTask(() =>
                    {
                        // Exercise the real event handlers, without opening an OS popup or moving the mouse.
                        tip.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.ToolTip.OpenedEvent));
                        var panel = (System.Windows.Controls.StackPanel)tip.Content;
                        return ((FilePreviewViewModel)panel.Children.OfType<StarvingDisk.Views.FilePreviewView>().Single().DataContext).PendingLoad;
                    }, app);
                    var hoverPanel = (System.Windows.Controls.StackPanel)tip.Content;
                    var hoverModel = (FilePreviewViewModel)hoverPanel.Children.OfType<StarvingDisk.Views.FilePreviewView>().Single().DataContext;
                    if (tip.IsOpen || hoverModel.Result?.Kind != FilePreviewKind.Image)
                        throw new InvalidOperationException("La comprobación de hover debe ser válida y fuera de pantalla.");
                    RenderHistory(hoverPanel, app, Path.Combine(output, $"preview-hover-{theme.ToString().ToLowerInvariant()}.png"), 360, 430);
                    tip.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.ToolTip.ClosedEvent));
                    if (hoverModel.Result is not null || tip.Content is not System.Windows.Controls.TextBlock)
                        throw new InvalidOperationException("El hover no liberó su contenido al cerrar.");
                }
                var previewItems = new[]
                {
                    new FileItem { FullPath = source, Name = Path.GetFileName(source), Extension = ".pdf", SizeBytes = 46, SuggestedAction = SuggestedAction.MoveToDocuments },
                    new FileItem { FullPath = Path.Combine(input, "Material de clase.zip"), Name = "Material de clase.zip", Extension = ".zip", SizeBytes = 54, SuggestedAction = SuggestedAction.Trash }
                };
                var previewWindow = new StarvingDisk.Views.PreviewWindow(impact.Build(previewItems, false, actions.GetDestinationFor), "Revisar 2 cambios", "Datos sintéticos · vista previa", false);
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    var previewContent = (System.Windows.FrameworkElement)previewWindow.Content;
                    previewContent.Measure(new System.Windows.Size(800, 660));
                    previewContent.Arrange(new System.Windows.Rect(0, 0, 800, 660));
                    previewContent.UpdateLayout();
                    app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(800, 660, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var background = new System.Windows.Media.DrawingVisual();
                    using (var drawing = background.RenderOpen()) drawing.DrawRectangle((System.Windows.Media.Brush)app.Resources["BgBrush"], null, new System.Windows.Rect(0, 0, 800, 660));
                    bitmap.Render(background); bitmap.Render(previewContent);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(output, $"confirmation-{theme.ToString().ToLowerInvariant()}.png"));
                    encoder.Save(file);
                }
                previewWindow.Close();
                vm.StatusText = "Datos sintéticos: operación cancelada después de completar dos cambios.";
                var observationTime = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
                var spaceObservation = new VolumeSpaceObservation(
                    new("C:\\", "volumen-sintetico", 512_000_000_000, 100_000_000_000, 95_000_000_000, observationTime, null),
                    new("C:\\", "volumen-sintetico", 512_000_000_000, 100_000_000_000, 95_000_000_000, observationTime.AddSeconds(2), null));
                vm.ActionVM.LastReport = new ActionBatchReport(5, 1, 1, 1, true, 1000, 2000,
                    [new ActionFailure("Clase.pdf", Path.Combine(input, "Universidad", "Calculo", "Clase.pdf"), "El archivo cambió después del análisis. Vuelve a analizar antes de moverlo.")], "Datos sintéticos para verificar la interfaz.")
                    { SpaceObservations = [spaceObservation], BytesSelectedForTrash = 4000 };
                var popup = (System.Windows.Controls.Primitives.Popup)window.FindName("ActivityPopup");
                var reportContent = (System.Windows.FrameworkElement)popup.Child;
                reportContent.DataContext = vm;
                ((System.Windows.Controls.Expander)window.FindName("FailureDetails")).IsExpanded = true;
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    reportContent.Measure(new System.Windows.Size(600, 480));
                    reportContent.Arrange(new System.Windows.Rect(0, 0, 600, 480));
                    reportContent.UpdateLayout();
                    app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(600, 480, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var background = new System.Windows.Media.DrawingVisual();
                    using (var drawing = background.RenderOpen()) drawing.DrawRectangle((System.Windows.Media.Brush)app.Resources["BgBrush"], null, new System.Windows.Rect(0, 0, 600, 480));
                    bitmap.Render(background); bitmap.Render(reportContent);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(output, $"operation-report-{theme.ToString().ToLowerInvariant()}.png"));
                    encoder.Save(file);
                }
                history.Add(new CleanupSession { FolderPath = input, MovedCount = 1, TrashedCount = 1,
                    BytesMoved = 1000, BytesTrashed = 2000, BytesSelectedForTrash = 4000,
                    SpaceObservations = [spaceObservation], Summary = "Datos sintéticos · dos cambios para verificar el historial." });
                var historyWindow = new StarvingDisk.Views.HistoryWindow(history, actions, vm.ActionVM);
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)historyWindow.Content, app,
                        Path.Combine(output, $"history-{theme.ToString().ToLowerInvariant()}.png"));
                }
                historyWindow.Close();
                var recoverySource = Path.Combine(root, "recuperacion-ejemplo.txt");
                File.WriteAllText(recoverySource, "Datos sintéticos para comprobar la revisión de una recuperación.");
                File.SetLastWriteTimeUtc(recoverySource, DateTime.UtcNow.AddDays(-90));
                var recoveryEntry = actions.MoveFile(recoverySource, Path.Combine(root, "recuperacion-destino"));
                var pendingSource = Path.Combine(root, "resultado-sin-confirmar.txt");
                File.WriteAllText(pendingSource, "Datos sintéticos: este archivo no se ha movido.");
                var pendingInfo = new FileInfo(pendingSource);
                var pendingRecord = actions.Journal.Prepare(ActionType.Move, pendingSource, Path.Combine(root, "pendiente", pendingInfo.Name),
                    new(pendingInfo.Length, pendingInfo.CreationTimeUtc, pendingInfo.LastWriteTimeUtc,
                        new FileStorageInfoReader().Read(pendingSource, pendingInfo.Length).Identity));
                var recoveryModel = new RecoveryViewModel(actions, vm.ActionVM);
                CompleteUiTask(recoveryModel.RefreshAsync, app);
                recoveryModel.Selected = recoveryModel.Records.Single(r => r.Record.Id == recoveryEntry.JournalId);
                CompleteUiTask(recoveryModel.ReviewAsync, app);
                var recoveryWindow = new StarvingDisk.Views.RecoveryWindow(recoveryModel);
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)recoveryWindow.Content, app,
                        Path.Combine(output, $"recovery-{theme.ToString().ToLowerInvariant()}.png"));
                }
                recoveryModel.Selected = recoveryModel.Records.Single(row => row.Record.Id == pendingRecord.Id);
                var reviewButton = FindVisuals<System.Windows.Controls.Button>((System.Windows.FrameworkElement)recoveryWindow.Content)
                    .Single(button => button.Command == recoveryModel.ReviewCommand);
                var pendingBytes = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(settings.FilePath)!, "operation-journal", pendingRecord.Id.ToString("N") + ".json"));
                CompleteUiTask(() => ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)reviewButton.Command).ExecuteAsync(null), app);
                if (recoveryModel.CanConfirm || !recoveryModel.ReviewText.Contains("Diagnóstico de ubicaciones") ||
                    !pendingBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(settings.FilePath)!, "operation-journal", pendingRecord.Id.ToString("N") + ".json"))) ||
                    !File.Exists(pendingSource) || File.Exists(pendingRecord.PlannedPath))
                    throw new InvalidOperationException("Revisar un pendiente debe diagnosticar sin completar el recibo ni modificar archivos.");
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)recoveryWindow.Content, app,
                        Path.Combine(output, $"recovery-pending-{theme.ToString().ToLowerInvariant()}.png"), 1000, 800);
                }
                recoveryWindow.Close();
                RenderDuplicateComparison(app, vm, input, output);
                RenderExternalDuplicateComparison(app, vm, input, output);
                RenderScanChanges(app, vm, window, input, output);
                RenderBaselineManager(app, vm, output);
                RenderFolderActivity(app, vm, input, output, activityMonitor);
                RenderSettingsPersistence(app, vm, window, output);
                RenderManualTrashActions(app, vm, window, root, output, () => reviewedManualTrash);
                RenderUnavailableRecycle(app, vm, root, output);
                RenderOutcomePresentation(app, vm, window, root, output);
                RenderWindowsFolderShortcuts(app, vm, window, root, output);
                RenderLocalOrganization(app, vm, root, output);
                RenderApplicationsReview(app, vm, root, output);
                RenderSettingsRecovery(app, vm, window, output);
                window.Close();
            }
            else window.ShowDialog();
            app.Shutdown();
            bindingCheck.Flush();
            if (verify && !string.IsNullOrWhiteSpace(bindingMessages.ToString()))
                throw new InvalidOperationException("La interfaz produjo avisos o errores de binding:\n" + bindingMessages);
        }
        finally
        {
            bindingLog.Flush();
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingLog);
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingCheck);
            if (!Path.GetFullPath(root).StartsWith(previewRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La carpeta de preview salió de su ubicación esperada.");
            Directory.Delete(root, recursive: true);
        }
    }

    private static T? FindVisual<T>(System.Windows.DependencyObject parent) where T : System.Windows.DependencyObject
    {
        if (parent is T match) return match;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindVisual<T>(System.Windows.Media.VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
        return null;
    }

    private static void RenderDuplicateComparison(App app, MainViewModel vm, string input, string output)
    {
        foreach (var kind in new[] { "text", "image" })
        {
            var files = new List<FileItem>();
            foreach (var folder in new[] { "Originales", "Copias para revisar" })
            {
                var directory = Path.Combine(input, "Comparación de duplicados", folder);
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, kind == "text" ? "Notas de cálculo y organización.txt" : "Colores.png");
                if (kind == "text") File.WriteAllText(path, "Notas de cálculo\n\nDos copias del mismo contenido.\nRevisa sus ubicaciones antes de decidir.\n\nLectura local, sin modificar archivos.");
                else File.Copy(Path.Combine(input, "Starving Preview", "Colores.png"), path);
                var info = new FileInfo(path);
                files.Add(new() { FullPath = path, Name = info.Name, Extension = info.Extension, SizeBytes = info.Length,
                    CreatedUtc = info.CreationTimeUtc, ModifiedUtc = info.LastWriteTimeUtc,
                    StorageInfo = new FileStorageInfoReader().Read(path, info.Length) });
            }
            CompleteUiTask(async () =>
            {
                var report = await new DuplicateDetectionService().DetectAsync(files);
                if (report.ConfirmedGroupCount != 1) throw new InvalidOperationException("La comparación necesita duplicados reales verificados.");
            }, app);
            var rows = files.Select(f => new FileItemViewModel(f)).ToArray();
            using var comparison = new DuplicateComparisonViewModel(rows, rows[0]);
            var comparisonWindow = new StarvingDisk.Views.DuplicateComparisonWindow(comparison);
            CompleteUiTask(() => { comparison.Start(); return Task.WhenAll(comparison.LeftPreview.PendingLoad, comparison.RightPreview.PendingLoad); }, app);
            var expected = kind == "text" ? FilePreviewKind.Text : FilePreviewKind.Image;
            if (comparison.LeftPreview.Result?.Kind != expected || comparison.RightPreview.Result?.Kind != expected)
                throw new InvalidOperationException("Ambos paneles deben mostrar contenido real.");
            var verify = (System.Windows.Controls.Button)comparisonWindow.FindName("VerifyPair");
            if (verify.Command != comparison.VerifyPairCommand || !verify.Command.CanExecute(null))
                throw new InvalidOperationException("La nueva verificación de duplicados no está enlazada.");
            CompleteUiTask(() => comparison.VerifyPairCommand.ExecuteAsync(null), app);
            CompleteUiTask(() => Task.WhenAll(comparison.LeftPreview.PendingLoad, comparison.RightPreview.PendingLoad), app);
            if (comparison.VerificationResult?.Outcome != DuplicatePairOutcome.Equal || rows.Any(row => row.IsSelected))
                throw new InvalidOperationException("La nueva lectura debe confirmar la pareja sin marcar archivos para limpiar.");
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                vm.SettingsVM.Theme = theme;
                RenderHistory((System.Windows.FrameworkElement)comparisonWindow.Content, app,
                    Path.Combine(output, $"duplicates-{kind}-{theme.ToString().ToLowerInvariant()}.png"), 1000, 700);
            }
            var left = (System.Windows.Controls.ComboBox)comparisonWindow.FindName("LeftCopy");
            left.SelectedItem = rows[1];
            if (!ReferenceEquals(comparison.LeftFile, rows[1]) || comparison.RightFile is null || ReferenceEquals(comparison.LeftFile, comparison.RightFile) || comparison.VerificationResult is not null)
                throw new InvalidOperationException("La selección de copias debe mantenerse distinta mediante los controles reales.");
            CompleteUiTask(() => Task.WhenAll(comparison.LeftPreview.PendingLoad, comparison.RightPreview.PendingLoad), app);
            if (kind == "text")
            {
                CompleteUiTask(() => comparison.VerifyPairCommand.ExecuteAsync(null), app);
                CompleteUiTask(() => Task.WhenAll(comparison.LeftPreview.PendingLoad, comparison.RightPreview.PendingLoad), app);
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)comparisonWindow.Content, app,
                        Path.Combine(output, $"duplicates-verified-{theme.ToString().ToLowerInvariant()}.png"), 1000, 700);
                }
                RenderDuplicateReadProgress(app, vm, rows, output);
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)comparisonWindow.Content, app,
                        Path.Combine(output, $"duplicates-compact-{theme.ToString().ToLowerInvariant()}.png"), 760, 570);
                }
                var changedCopy = comparison.RightFile!.Model;
                var previous = File.ReadAllText(changedCopy.FullPath);
                File.WriteAllText(changedCopy.FullPath, "X" + previous[1..]);
                File.SetLastWriteTimeUtc(changedCopy.FullPath, changedCopy.ModifiedUtc);
                CompleteUiTask(() => comparison.VerifyPairCommand.ExecuteAsync(null), app);
                CompleteUiTask(() => Task.WhenAll(comparison.LeftPreview.PendingLoad, comparison.RightPreview.PendingLoad), app);
                if (comparison.VerificationResult?.Outcome != DuplicatePairOutcome.Different || comparison.RightPreview.Result?.Text?.StartsWith("X", StringComparison.Ordinal) != true || rows.Any(row => row.IsSelected))
                    throw new InvalidOperationException("La nueva lectura debe detectar el contenido distinto con tamaño/fecha conservados y refrescar la vista previa sin seleccionar archivos.");
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)comparisonWindow.Content, app,
                        Path.Combine(output, $"duplicates-different-{theme.ToString().ToLowerInvariant()}.png"), 1000, 700);
                }
                File.Delete(comparison.RightFile!.FullPath); // Only this fixture, to verify a stale analysis fails visibly.
                CompleteUiTask(() => comparison.VerifyPairCommand.ExecuteAsync(null), app);
                CompleteUiTask(() => Task.WhenAll(comparison.LeftPreview.PendingLoad, comparison.RightPreview.PendingLoad), app);
                if (comparison.RightPreview.Result?.Kind != FilePreviewKind.None || comparison.VerificationResult?.Outcome != DuplicatePairOutcome.Unavailable)
                    throw new InvalidOperationException("Una copia desaparecida no debe conservar una vista previa anterior.");
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
                {
                    vm.SettingsVM.Theme = theme;
                    RenderHistory((System.Windows.FrameworkElement)comparisonWindow.Content, app,
                        Path.Combine(output, $"duplicates-unavailable-{theme.ToString().ToLowerInvariant()}.png"), 1000, 700);
                }
            }
            comparisonWindow.Close();
        }
    }

    private static void RenderExternalDuplicateComparison(App app, MainViewModel main, string input, string output)
    {
        var ownDirectory = Path.Combine(input, "Comparación externa");
        var externalDirectory = Path.Combine(Path.GetDirectoryName(input)!, "Referencia externa de prueba");
        Directory.CreateDirectory(ownDirectory); Directory.CreateDirectory(externalDirectory);
        var sourcePath = Path.Combine(ownDirectory, "Documento local.txt");
        var copyPath = Path.Combine(externalDirectory, "Copia archivada.txt");
        File.WriteAllText(sourcePath, "Documento de prueba\n\nEsta copia local se compara con una referencia externa de solo lectura.\n");
        File.Copy(sourcePath, copyPath);
        var source = VerifiedFileHasher.Capture(sourcePath);
        CompleteUiTask(async () =>
        {
            var report = await new CrossFolderDuplicateService().DetectAsync([source], [externalDirectory]);
            if (report.ConfirmedGroupCount != 1) throw new InvalidOperationException("La referencia externa necesita una coincidencia real verificada.");
        }, app);
        var row = new FileItemViewModel(source) { IsSelected = true };
        var inventory = new[] { row };
        using var model = new DuplicateComparisonViewModel(inventory, row);
        var window = new StarvingDisk.Views.DuplicateComparisonWindow(model);
        CompleteUiTask(() => { model.Start(); return Task.WhenAll(model.LeftPreview.PendingLoad, model.RightPreview.PendingLoad); }, app);
        var verify = (System.Windows.Controls.Button)window.FindName("VerifyPair");
        if (verify.Command != model.VerifyPairCommand || model.RightFile!.CanSelect || model.RightFile.CanApply ||
            model.RightFile.FullPath != copyPath || inventory.Length != 1 || !row.IsSelected)
            throw new InvalidOperationException("La copia externa entró en el inventario de limpieza o perdió su restricción de solo lectura.");
        CompleteUiTask(() => model.VerifyPairCommand.ExecuteAsync(null), app);
        CompleteUiTask(() => Task.WhenAll(model.LeftPreview.PendingLoad, model.RightPreview.PendingLoad), app);
        if (model.VerificationResult?.Outcome != DuplicatePairOutcome.Equal || model.RightPreview.Result?.Kind != FilePreviewKind.Text)
            throw new InvalidOperationException("La pareja externa no pudo volver a verificarse o no mostró texto real.");
        Capture("external");
        File.Delete(copyPath); // Own fixture only: an unavailable external reference must never reuse equality.
        CompleteUiTask(() => model.VerifyPairCommand.ExecuteAsync(null), app);
        CompleteUiTask(() => Task.WhenAll(model.LeftPreview.PendingLoad, model.RightPreview.PendingLoad), app);
        if (model.VerificationResult?.Outcome != DuplicatePairOutcome.Unavailable || model.RightPreview.Result?.Kind != FilePreviewKind.None ||
            !row.IsSelected || inventory.Length != 1 || !File.Exists(sourcePath))
            throw new InvalidOperationException("La referencia desaparecida conservó igualdad/vista previa o alteró la selección original.");
        Capture("external-unavailable");
        window.Close();
        void Capture(string state)
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                RenderHistory((System.Windows.FrameworkElement)window.Content, app,
                    Path.Combine(output, $"duplicates-{state}-{theme.ToString().ToLowerInvariant()}.png"), 1000, 740);
            }
        }
    }

    private sealed class ProgressPreviewVerifier : IDuplicatePairVerifier
    {
        public TaskCompletionSource<DuplicatePairVerification> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IProgress<DuplicatePairProgress>? Progress { get; private set; }
        public Task<DuplicatePairVerification> VerifyAsync(FileItem left, FileItem right, CancellationToken token = default,
            IProgress<DuplicatePairProgress>? progress = null)
        {
            Progress = progress;
            progress?.Report(new(left.SizeBytes, left.SizeBytes + right.SizeBytes, DuplicatePairPhase.FirstCopy));
            return Completion.Task; // Controlled halfway state; real byte reporting is covered by native service tests.
        }
    }

    private static void RenderDuplicateReadProgress(App app, MainViewModel main, FileItemViewModel[] rows, string output)
    {
        var controlled = new ProgressPreviewVerifier();
        using var model = new DuplicateComparisonViewModel(rows, rows[0], pairVerifier: controlled);
        var window = new StarvingDisk.Views.DuplicateComparisonWindow(model);
        try
        {
            CompleteUiTask(() => { model.Start(); return Task.WhenAll(model.LeftPreview.PendingLoad, model.RightPreview.PendingLoad); }, app);
            Task pending = Task.CompletedTask;
            CompleteUiTask(() => { pending = model.VerifyPairCommand.ExecuteAsync(null); return Task.Delay(1); }, app);
            app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            var bar = (System.Windows.Controls.ProgressBar)window.FindName("PairReadProgress");
            var cancel = (System.Windows.Controls.Button)window.FindName("CancelPairVerification");
            var chooser = (System.Windows.Controls.ComboBox)window.FindName("LeftCopy");
            if (!model.IsVerifying || model.VerificationResult is not null || model.VerificationProgressPercent != 50 ||
                bar.Value != 50 || bar.IsIndeterminate || chooser.IsEnabled || cancel.Command != model.CancelPairVerificationCommand || !cancel.Command.CanExecute(null))
                throw new InvalidOperationException("El progreso a mitad de lectura o sus controles no están enlazados.");
            Capture("reading");
            cancel.Command.Execute(null);
            controlled.Progress!.Report(new(rows[0].SizeBytes + rows[1].SizeBytes, rows[0].SizeBytes + rows[1].SizeBytes, DuplicatePairPhase.Validating));
            controlled.Completion.SetResult(new(DuplicatePairOutcome.Equal, "Respuesta tardía controlada."));
            CompleteUiTask(() => pending, app);
            app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (model.IsVerifying || model.VerificationResult is not null || !model.VerificationStatus.Contains("cancelada") ||
                model.VerificationProgressPercent != 50 || !chooser.IsEnabled || rows.Any(row => row.IsSelected))
                throw new InvalidOperationException("Cancelar no descartó el progreso/resultado tardío o alteró la selección.");
            Capture("cancelled");
        }
        finally { model.Dispose(); controlled.Completion.TrySetCanceled(); window.Close(); }

        void Capture(string state)
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                RenderHistory((System.Windows.FrameworkElement)window.Content, app,
                    Path.Combine(output, $"duplicates-{state}-{theme.ToString().ToLowerInvariant()}.png"), 1000, 740);
            }
        }
    }

    private static void RenderScanChanges(App app, MainViewModel main, MainWindow window, string input, string output)
    {
        var root = Path.Combine(input, "Novedades de almacenamiento");
        void FileOfSize(string relative, long size)
        {
            var path = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write); file.SetLength(size);
        }
        FileOfSize(@"Vídeos\Edición.mov", 2_000_000);
        FileOfSize(@"Documentos\Conservar.pdf", 250_000);
        FileOfSize(@"Archivo\Notas antiguas.txt", 20_000);
        FileOfSize("desktop.ini", 20); // A fixed policy exclusion must not disable the everyday Downloads/Documents case.
        var model = main.ChangesVM;
        main.ScanVM.SelectFolder(root);
        var first = new FileScanService().ScanAsync(root, scanOptions: new ScanOptions { IncludeSubfolders = true }).GetAwaiter().GetResult();
        if (first.RootIdentity is null || first.ProtectedSkippedCount != 1 || first.UnreadableCount != 0 || first.StopReason is not null)
            throw new InvalidOperationException("La referencia requiere identidad y solo la exclusión fija de desktop.ini.");
        Observe(first);
        Capture("first");
        main.OpenReviewViewCommand.Execute("Changes");
        if (main.Files.Count != 0 || !main.EmptyListTitle.Contains("comparación")) throw new InvalidOperationException("La primera referencia no debe inventar novedades.");
        CaptureReview("first");
        FileOfSize(@"Vídeos\Edición.mov", 14_000_000);
        Directory.CreateDirectory(Path.Combine(root, "Descargas"));
        File.WriteAllText(Path.Combine(root, @"Descargas\Notas nuevas.txt"), "Una novedad que puedes inspeccionar.\n\nContenido real de prueba, de solo lectura.\nLa navegación no marca archivos para limpiar.");
        File.Delete(Path.Combine(root, @"Archivo\Notas antiguas.txt"));
        var second = new FileScanService().ScanAsync(root, scanOptions: new ScanOptions { IncludeSubfolders = true }).GetAwaiter().GetResult();
        Observe(second);
        if (!model.Report.Compared || model.Report.Added != 1 || model.Report.Modified != 1 || model.Report.NotSeen != 1 || model.Report.Growth.Count != 2)
            throw new InvalidOperationException("La comparación debe reflejar el cambio de archivos reales entre dos análisis.");
        Capture("changes");
        var partial = new ScanResult { FolderPath = root, Files = [], IncludesSubfolders = true, RootIdentity = first.RootIdentity, StopReason = "límite de prueba" };
        Observe(partial);
        if (model.Report.Compared || model.HasChanges) throw new InvalidOperationException("Un análisis parcial no puede producir falsas ausencias.");
        Capture("partial");
        var unchanged = new FileScanService().ScanAsync(root, scanOptions: new ScanOptions { IncludeSubfolders = true }).GetAwaiter().GetResult();
        Observe(unchanged);
        if (!model.ShowNoChanges) throw new InvalidOperationException("El análisis parcial no debe haber sustituido la referencia completa.");
        Capture("unchanged");
        main.OpenReviewViewCommand.Execute("Changes");
        if (main.Files.Count != 0 || main.EmptyListTitle != "Sin archivos nuevos o modificados") throw new InvalidOperationException("La vista de novedades debe explicar una comparación sin cambios presentes.");
        CaptureReview("unchanged");
        void CaptureReview(string state)
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                RenderHistory((System.Windows.FrameworkElement)window.Content, app,
                    Path.Combine(output, $"changes-review-{state}-{theme.ToString().ToLowerInvariant()}.png"), 1140, 740);
                var tab = FindVisuals<System.Windows.Controls.RadioButton>((System.Windows.FrameworkElement)window.Content).Single(b => Equals(b.CommandParameter, "Changes"));
                if (tab.IsChecked != true) throw new InvalidOperationException("La pestaña real de novedades debe reflejar el filtro activo.");
            }
        }
        void Observe(ScanResult scan)
        {
            main.ScanVM.LastResult = scan;
            CompleteUiTask(() => { main.Receive(new ScanCompletedMessage(scan.Files.ToList(), scan)); return model.PendingLoad; }, app);
        }
        void Capture(string state)
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                var view = new StarvingDisk.Views.ScanChangesView { DataContext = model };
                ((System.Windows.Controls.Expander)view.FindName("GrowthDetails")).IsExpanded = true;
                ((System.Windows.Controls.Expander)view.FindName("ChangeDetails")).IsExpanded = true;
                RenderHistory(view, app, Path.Combine(output, $"changes-{state}-{theme.ToString().ToLowerInvariant()}.png"), 920, 760);
                if (state == "changes" && theme == AppTheme.Light)
                {
                    var added = model.Report.Changes.Single(c => c.Kind == ScanChangeKind.Added);
                    var missing = model.Report.Changes.Single(c => c.Kind == ScanChangeKind.NotSeen);
                    if (model.InspectCommand.CanExecute(missing)) throw new InvalidOperationException("Una ruta no observada no debe permitir inspección.");
                    var selected = main.SelectedCount;
                    var review = (System.Windows.Controls.Button)view.FindName("ReviewCurrentChanges");
                    main.SearchText = "sin coincidencias de prueba";
                    if (review.Command != model.ReviewChangesCommand || !review.Command.CanExecute(null)) throw new InvalidOperationException("El acceso real a las novedades no está conectado.");
                    review.Command.Execute(null);
                    if (main.ActiveSection != "AutoClean" || main.ReviewView != ReviewView.Changes || main.Files.Count != 2 || main.MatchingFilesCount != 2 || main.SearchText != "" || main.SelectedCount != selected)
                        throw new InvalidOperationException("El acceso debe mostrar las dos novedades actuales sin cambiar la selección de limpieza.");
                    CaptureReview("changes");
                    main.SearchText = "notas nuevas";
                    if (main.Files.Count != 1 || main.Files[0].Name != "Notas nuevas.txt") throw new InvalidOperationException("La búsqueda debe combinarse con el filtro de novedades.");
                    CaptureReview("search");
                    main.SearchText = "inexistente en novedades";
                    if (main.Files.Count != 0 || main.EmptyListTitle != "Sin novedades con estos filtros") throw new InvalidOperationException("El estado vacío debe distinguir un filtro sin coincidencias.");
                    CaptureReview("filtered-empty");
                    main.ClearListFiltersCommand.Execute(null);
                    if (main.Files.Count != 3 || main.SelectedCount != selected || main.ReviewView != ReviewView.All) throw new InvalidOperationException("Restablecer filtros debe volver al inventario completo sin alterar selección.");
                    main.OpenReviewViewCommand.Execute("Changes");
                    var list = (System.Windows.Controls.ListBox)view.FindName("ChangesList");
                    list.ScrollIntoView(added); view.UpdateLayout();
                    var button = FindVisuals<System.Windows.Controls.Button>(view).Single(b => ReferenceEquals(b.CommandParameter, added));
                    if (button.Command != model.InspectCommand || !button.Command.CanExecute(added)) throw new InvalidOperationException("El botón real de inspección no está conectado.");
                    button.Command.Execute(added);
                    CompleteUiTask(() => main.MapVM.Preview.PendingLoad, app);
                    if (main.ActiveSection != "DiskMap" || main.MapVM.SelectedFile?.FullPath != Path.Combine(root, added.RelativePath) ||
                        main.MapVM.Preview.Result?.Kind != FilePreviewKind.Text || main.SelectedCount != selected)
                        throw new InvalidOperationException("La novedad debe abrir el inspector con texto real sin cambiar la selección de limpieza.");
                    foreach (var inspectorTheme in new[] { AppTheme.Dark, AppTheme.Light })
                    {
                        main.SettingsVM.Theme = inspectorTheme;
                        RenderHistory((System.Windows.FrameworkElement)window.Content, app, Path.Combine(output, $"changes-inspector-{inspectorTheme.ToString().ToLowerInvariant()}.png"), 1140, 740);
                    }
                    foreach (var growth in model.Report.Growth)
                    {
                        var explore = FindVisuals<System.Windows.Controls.Button>(view).Single(b => ReferenceEquals(b.CommandParameter, growth));
                        if (explore.Command != model.ExploreCommand || !explore.Command.CanExecute(growth)) throw new InvalidOperationException("El botón real de exploración no está conectado.");
                        explore.Command.Execute(growth);
                        if (main.MapVM.CurrentPath != Path.GetFullPath(Path.Combine(root, growth.InventoryPath)) || main.MapVM.SelectedFile is not null)
                            throw new InvalidOperationException("La zona con crecimiento debe navegar a su carpeta del inventario.");
                    }
                    main.ActiveSection = "Overview";
                }
            }
        }
    }

    private static void RenderBaselineManager(App app, MainViewModel main, string output)
    {
        var directory = Path.Combine(Path.GetDirectoryName(main.SettingsStore.FilePath)!, "scan-baselines");
        var store = new ScanBaselineStore(directory);
        var fake = new ScanResult { FolderPath = @"Z:\Archivo desconectado de prueba", Files = [], RootIdentity = new(1, 77, 0) };
        var orphan = new ScanResult { FolderPath = fake.FolderPath, Files = [], RootIdentity = fake.RootIdentity, IncludesSubfolders = true };
        CompleteUiTask(async () => { await store.ObserveAsync(fake); await store.ObserveAsync(orphan); }, app);
        var damagedPath = Path.Combine(directory, store.ReferenceKey(fake.FolderPath, false) + ".json");
        var orphanPath = Path.Combine(directory, store.ReferenceKey(fake.FolderPath, true) + ".json");
        if (Path.GetDirectoryName(Path.GetFullPath(damagedPath)) != Path.GetFullPath(directory) || Path.GetDirectoryName(Path.GetFullPath(orphanPath)) != Path.GetFullPath(directory))
            throw new IOException("Los registros de prueba salieron del almacén aislado.");
        File.WriteAllText(damagedPath, "{registro incompleto de prueba");
        File.Move(orphanPath, orphanPath + ".bak");
        using var manager = main.ChangesVM.CreateReferenceManager();
        manager.ReferenceForgotten += entry => main.ChangesVM.ReferenceForgotten(entry.Key);
        CompleteUiTask(manager.RefreshAsync, app);
        if (manager.References.Count < 4) throw new InvalidOperationException("Deben aparecer referencias válidas, dañada y solo respaldo.");
        var currentKey = store.ReferenceKey(main.ScanVM.FolderPath, main.ScanVM.LastResult!.IncludesSubfolders);
        manager.Selected = manager.References.Single(entry => entry.Key == currentKey);
        var window = new StarvingDisk.Views.BaselineManagerWindow(manager);
        Capture("saved");
        var choose = (System.Windows.Controls.Button)window.FindName("ChooseReferenceFolder");
        if (choose.Command != manager.ChooseFolderCommand || !choose.Command.CanExecute(null))
            throw new InvalidOperationException("La acción real de elegir carpeta no está conectada.");
        var folderBefore = main.ScanVM.FolderPath;
        var resultBefore = main.ScanVM.LastResult;
        manager.FolderSelectionRequested += main.ChooseBaselineFolder;
        manager.Selected = manager.References.Single(entry => entry.FolderPath == fake.FolderPath && entry.Recursive == true);
        choose.Command.Execute(null);
        if (main.ScanVM.FolderPath != folderBefore || !ReferenceEquals(main.ScanVM.LastResult, resultBefore) || !manager.Status.Contains("no está disponible"))
            throw new InvalidOperationException("Una carpeta no disponible no debe reemplazar el inventario activo.");
        Capture("unavailable");
        manager.Selected = manager.References.Single(entry => entry.FolderPath is null);
        if (choose.Command.CanExecute(null)) throw new InvalidOperationException("Un registro dañado no debe permitir elegir carpeta.");
        Capture("invalid");
        var command = ((System.Windows.Controls.Button)window.FindName("ForgetReference")).Command;
        if (command != manager.ForgetSelectedCommand || !command.CanExecute(null)) throw new InvalidOperationException("La acción real de olvidar no está conectada.");
        CompleteUiTask(() => manager.ForgetSelectedCommand.ExecuteAsync(null), app);
        if (File.Exists(damagedPath) || !main.ChangesVM.Report.Compared) throw new InvalidOperationException("Olvidar otra referencia no debe invalidar la comparación actual.");
        manager.Selected = manager.References.Single(entry => entry.Key == currentKey);
        var originals = main.ScanVM.LastResult.Files.ToDictionary(file => file.FullPath, file => (new FileInfo(file.FullPath).Length, File.GetLastWriteTimeUtc(file.FullPath)));
        CompleteUiTask(() => manager.ForgetSelectedCommand.ExecuteAsync(null), app);
        if (main.ChangesVM.Report.Compared || main.ChangesVM.ReviewChangesCommand.CanExecute(null)) throw new InvalidOperationException("Olvidar la referencia activa debe invalidar sus novedades.");
        while (manager.References.Any(entry => entry.CanForget))
        {
            var count = manager.References.Count;
            manager.Selected = manager.References.First(entry => entry.CanForget);
            CompleteUiTask(() => manager.ForgetSelectedCommand.ExecuteAsync(null), app);
            if (manager.References.Count >= count) throw new InvalidOperationException("El gestor debe retirar solo los registros seleccionados.");
        }
        if (manager.References.Count != 0) throw new InvalidOperationException("El almacén de prueba debe terminar sin referencias.");
        foreach (var file in originals)
            if (!File.Exists(file.Key) || new FileInfo(file.Key).Length != file.Value.Length || File.GetLastWriteTimeUtc(file.Key) != file.Value.Item2)
                throw new InvalidOperationException("El gestor alteró un archivo original de prueba.");
        Capture("empty"); window.Close();
        // Exercise the bound command against a real, isolated folder and its saved recursive scope.
        var chosenFolder = Path.Combine(Path.GetDirectoryName(main.SettingsStore.FilePath)!, "Carpeta guardada");
        Directory.CreateDirectory(chosenFolder);
        File.WriteAllText(Path.Combine(chosenFolder, "Conservar.txt"), "El acceso no analiza ni modifica este archivo.");
        CompleteUiTask(() => store.ObserveAsync(new ScanResult { FolderPath = chosenFolder, IncludesSubfolders = true, Files = [], RootIdentity = new(1, 88, 0) }), app);
        using var choiceManager = main.ChangesVM.CreateReferenceManager();
        CompleteUiTask(choiceManager.RefreshAsync, app);
        choiceManager.Selected = choiceManager.References.Single(entry => entry.FolderPath == chosenFolder);
        choiceManager.FolderSelectionRequested += main.ChooseBaselineFolder;
        var choiceWindow = new StarvingDisk.Views.BaselineManagerWindow(choiceManager);
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            main.SettingsVM.Theme = theme;
            RenderHistory((System.Windows.FrameworkElement)choiceWindow.Content, app, Path.Combine(output, $"baselines-choose-{theme.ToString().ToLowerInvariant()}.png"), 1000, 680);
        }
        ((System.Windows.Controls.Button)choiceWindow.FindName("ChooseReferenceFolder")).Command.Execute(null);
        if (main.ScanVM.FolderPath != chosenFolder || !main.ScanVM.IncludeSubfolders || main.ScanVM.IsBusy || main.ScanVM.LastResult is not null ||
            main.HasScanResults || main.ActiveSection != "Overview" || choiceManager.ChooseFolderCommand.CanExecute(null) ||
            File.ReadAllText(Path.Combine(chosenFolder, "Conservar.txt")) != "El acceso no analiza ni modifica este archivo.")
            throw new InvalidOperationException("Elegir carpeta debe cerrar el gestor, recuperar su alcance y esperar un análisis manual.");
        void Capture(string state)
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                RenderHistory((System.Windows.FrameworkElement)window.Content, app, Path.Combine(output, $"baselines-{state}-{theme.ToString().ToLowerInvariant()}.png"), 1000, 680);
            }
        }
    }

    private static void RenderManualTrashActions(App app, MainViewModel main, MainWindow window, string root,
        string output, Func<ImpactPreview?> reviewedPreview)
    {
        var folder = Path.Combine(root, "Papelera manual"); Directory.CreateDirectory(folder);
        var firstPath = Path.Combine(folder, "Primero.dat"); var hiddenPath = Path.Combine(folder, "Oculto.dat");
        File.WriteAllText(firstPath, "Primero: archivo de prueba que permanece intacto.");
        File.WriteAllText(hiddenPath, "Oculto: archivo de prueba que permanece intacto.");
        File.SetLastAccessTimeUtc(firstPath, DateTime.UtcNow.AddDays(-130));
        main.ScanVM.SelectFolder(root); main.ScanVM.IncludeSubfolders = true;
        CompleteUiTask(() => main.ScanVM.ScanCommand.ExecuteAsync(null), app);
        CompleteUiTask(() => main.ChangesVM.PendingLoad, app);
        main.OpenReviewViewCommand.Execute("All");
        main.SearchText = "Primero.dat";
        var inventoryFile = main.Files.Single(file => file.FullPath == firstPath);
        var contentBeforeReview = (System.Windows.FrameworkElement)window.Content;
        RenderHistory(contentBeforeReview, app, Path.Combine(output, "inventory-folder-review.png"), 960, 740);
        var trashFile = FindVisuals<System.Windows.Controls.Button>(contentBeforeReview).Single(button =>
            button.Command == main.ActionVM.TrashFileCommand && ReferenceEquals(button.CommandParameter, inventoryFile));
        if (main.ScanVM.LastResult?.IncludesSubfolders != true || !inventoryFile.CanSendToRecycleBin || main.HasSelection ||
            main.ActionVM.TrashSelectedCommand.CanExecute(null) || trashFile.ActualWidth <= 0 || !trashFile.IsEnabled)
            throw new InvalidOperationException("El inventario debe permitir revisar un archivo sin marcarlo automáticamente.");
        main.SearchText = "";
        var dateFilter = (System.Windows.Controls.ComboBox)window.FindName("DateReviewFilter");
        dateFilter.SetCurrentValue(System.Windows.Controls.Primitives.Selector.SelectedValueProperty, FileDateFilter.Accessed90);
        dateFilter.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedValueProperty)?.UpdateSource();
        if (main.Files.Count != 1 || main.Files[0].FullPath != firstPath || main.HasSelection || !main.ShowAccessEvidenceHint)
            throw new InvalidOperationException("El filtro de acceso debe mostrar el archivo de prueba sin marcarlo.");
        inventoryFile.IsDetailsExpanded = true;
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            main.SettingsVM.Theme = theme;
            RenderHistory(contentBeforeReview, app, Path.Combine(output, $"file-dates-{theme.ToString().ToLowerInvariant()}.png"), 960, 740);
            if (!FindVisuals<System.Windows.Controls.TextBlock>(contentBeforeReview).Any(text => text.Text == inventoryFile.FileDatesText && text.ActualHeight > 0))
                throw new InvalidOperationException("Los detalles del archivo deben mostrar la fecha de acceso registrada.");
            var accessHint = FindVisuals<System.Windows.Controls.TextBlock>(contentBeforeReview).Single(text => text.Text.StartsWith("Windows puede demorar", StringComparison.Ordinal));
            if (accessHint.Visibility != System.Windows.Visibility.Visible || accessHint.ActualHeight <= 0)
                throw new InvalidOperationException($"El filtro debe mostrar cómo interpretar el acceso registrado. Visibilidad {accessHint.Visibility}, altura {accessHint.ActualHeight}.");
        }
        inventoryFile.IsDetailsExpanded = false;
        main.ClearListFiltersCommand.Execute(null);
        main.SearchText = "Primero.dat";
        CompleteUiTask(() => main.ActionVM.TrashFileCommand.ExecuteAsync(inventoryFile), app);
        var singleReview = reviewedPreview();
        if (singleReview?.TrashCount != 1 || singleReview.Items.Single().SourcePath != firstPath || !File.Exists(firstPath))
            throw new InvalidOperationException("La revisión individual del inventario debe incluir solo su archivo y respetar Cancelar.");
        inventoryFile.IsSelected = true;
        if (!main.ActionVM.TrashSelectedCommand.CanExecute(null))
            throw new InvalidOperationException("Los archivos marcados en el inventario deben admitir la revisión colectiva.");
        main.ScanVM.IncludeSubfolders = false;
        main.ScanVM.SelectFolder(folder);
        CompleteUiTask(() => main.ScanVM.ScanCommand.ExecuteAsync(null), app);
        CompleteUiTask(() => main.ChangesVM.PendingLoad, app);
        main.OpenReviewViewCommand.Execute("All");
        var files = main.Files.ToArray();
        foreach (var file in files) file.IsSelected = false;
        var trash = (System.Windows.Controls.Button)window.FindName("TrashSelectedButton");
        var proposals = (System.Windows.Controls.Button)window.FindName("ReviewSuggestionsButton");
        if (files.Length != 2 || trash.Command != main.ActionVM.TrashSelectedCommand ||
            proposals.Command != main.ActionVM.ApplySelectedCommand || main.ActionVM.TrashSelectedCommand.CanExecute(null))
            throw new InvalidOperationException("La papelera manual debe tener su propio comando y exigir selección.");
        foreach (var file in files) file.IsSelected = true;
        main.SearchText = "Primero";
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
        if (main.HiddenSelectedCount != 1 || !trash.IsEnabled)
            throw new InvalidOperationException("La selección oculta debe anunciarse y conservarse en la revisión manual.");
        var report = main.ActionVM.LastReport;
        CompleteUiTask(() => main.ActionVM.TrashSelectedCommand.ExecuteAsync(null), app);
        var reviewed = reviewedPreview() ?? throw new InvalidOperationException("Falta la revisión del comando real de papelera.");
        if (reviewed.TrashCount != 2 || reviewed.MoveCount != 0 ||
            !reviewed.Items.Select(item => item.SourcePath).ToHashSet().SetEquals(new[] { firstPath, hiddenPath }) ||
            main.ActionVM.LastReport != report || files.Any(file => !file.IsSelected || file.SuggestedAction != SuggestedAction.Review) ||
            !File.ReadAllText(firstPath).StartsWith("Primero:") || !File.ReadAllText(hiddenPath).StartsWith("Oculto:"))
            throw new InvalidOperationException("Cancelar debe conservar los archivos/propuestas y revisar también las marcas ocultas.");
        foreach (var width in new[] { 1180, 960 })
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            main.SettingsVM.Theme = theme;
            var content = (System.Windows.FrameworkElement)window.Content;
            RenderHistory(content, app, Path.Combine(output, $"manual-trash-{(width == 960 ? "compact" : "normal")}-{theme.ToString().ToLowerInvariant()}.png"), width, 740);
            var trashBounds = trash.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(trash.RenderSize));
            var proposalBounds = proposals.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(proposals.RenderSize));
            if (trashBounds.Left < 0 || trashBounds.Right > width || trashBounds.Bottom > 740 ||
                trashBounds.Width < 120 || trashBounds.Height < 30 || trashBounds.IntersectsWith(proposalBounds))
                throw new InvalidOperationException("Las acciones manuales deben caber sin recorte ni solapamiento.");
            var dialog = new StarvingDisk.Views.PreviewWindow(reviewed, "Enviar 2 archivos a papelera",
                "Selección manual · comprueba las rutas, incluidas las marcas ocultas.", false);
            if (dialog.DataContext is not StarvingDisk.Views.PreviewWindowModel model ||
                !model.Note.Contains("vaciar la papelera desde Windows") || !model.Note.Contains("pierdes la posibilidad de deshacer"))
                throw new InvalidOperationException("La revisión debe explicar cómo se libera espacio y termina Deshacer.");
            if (width == 960)
                RenderHistory((System.Windows.FrameworkElement)dialog.Content, app,
                    Path.Combine(output, $"manual-trash-confirmation-{theme.ToString().ToLowerInvariant()}.png"), 720, 560);
            dialog.Close();
        }
        var first = files.Single(file => file.FullPath == firstPath);
        main.KeepFileCommand.Execute(first);
        first.IsSelected = true;
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            main.SettingsVM.Theme = theme;
            RenderHistory((System.Windows.FrameworkElement)window.Content, app,
                Path.Combine(output, $"manual-trash-blocked-{theme.ToString().ToLowerInvariant()}.png"), 960, 740);
            if (trash.IsEnabled || !main.ActionVM.TrashSelectionHint.Contains("conservados"))
                throw new InvalidOperationException("Conservar debe bloquear el envío manual de la selección completa.");
        }
        main.SearchText = "";
    }

    private static void RenderUnavailableRecycle(App app, MainViewModel main, string root, string output)
    {
        var row = new FileItemViewModel(new FileItem
        {
            FullPath = Path.Combine(root, "Prueba de unidad sin Papelera.txt"),
            Name = "Prueba de unidad sin Papelera.txt", Extension = ".txt", SizeBytes = 4096,
            IsProtected = true, IsProtectedByRecency = true
        });
        var window = new StarvingDisk.Views.UnavailableRecycleWindow([row]);
        try
        {
            var content = (System.Windows.FrameworkElement)window.Content;
            var delete = (System.Windows.Controls.Button)window.FindName("DeleteButton");
            var acknowledged = (System.Windows.Controls.CheckBox)window.FindName("Acknowledged");
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                acknowledged.IsChecked = false;
                RenderHistory(content, app, Path.Combine(output, $"unavailable-recycle-{theme.ToString().ToLowerInvariant()}.png"), 620, 310);
                if (delete.IsEnabled || delete.IsDefault)
                    throw new InvalidOperationException("La eliminación permanente debe exigir aceptación y carecer de acción predeterminada.");
                if (!FindVisuals<System.Windows.Controls.TextBlock>(content).Any(text =>
                        text.Text.Contains("Modificado recientemente") && text.Visibility == System.Windows.Visibility.Visible))
                    throw new InvalidOperationException("La revisión individual debe advertir que el archivo es reciente.");
                acknowledged.IsChecked = true;
                app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
                if (!delete.IsEnabled)
                    throw new InvalidOperationException("La aceptación explícita debe habilitar la eliminación permanente.");
            }
        }
        finally { window.Close(); }
    }

    private static void RenderOutcomePresentation(App app, MainViewModel main, MainWindow window, string root, string output)
    {
        var folder = Path.Combine(root, "Resultados de prueba"); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Pendiente.dat"); File.WriteAllText(path, "Contenido de prueba intacto.");
        main.ScanVM.SelectFolder(folder);
        foreach (var state in new[] { "review", "partial", "recycled", "failed" })
        {
            var file = new FileItem { FullPath = path, Name = "Pendiente.dat", Extension = ".dat", SizeBytes = 28,
                IsProtected = true, Reason = "Protegido · datos sintéticos" };
            var files = state == "review" ? new List<FileItem> { file } : [];
            var result = new ScanResult { FolderPath = folder, Files = files, UnreadableCount = state == "partial" ? 1 : 0 };
            main.ScanVM.LastResult = result;
            CompleteUiTask(() =>
            {
                main.Receive(new ScanCompletedMessage(files, result));
                return main.ChangesVM.PendingLoad;
            }, app);
            if (state is "recycled" or "failed")
            {
                var report = new ActionBatchReport(1, 0, state == "recycled" ? 1 : 0, state == "failed" ? 1 : 0,
                    false, 0, state == "recycled" ? 28 : 0, [], "Datos sintéticos de presentación");
                main.ActionVM.LastReport = report;
                main.ReceiveActionCompleted(new(false, report.Completed, report.Failed, [],
                    state == "recycled" ? "Datos sintéticos: 1 archivo enviado a papelera; no acredita espacio liberado."
                        : "Datos sintéticos: operación con incidencia; revisa el informe.", "", false, report.Failed > 0));
            }
            main.ActiveSection = "Overview";
            if (main.SafeCtaText != (state == "review" ? "Archivos pendientes de revisión" : "Sin archivos en el inventario actual") ||
                main.WindowTitleText.Contains("impecable") || main.SummaryPanelTitle.Contains("todo en orden") ||
                main.SummaryCards.Any(card => card.Value is "Impecable" or "Hecha" || card.Subtitle.Contains("Todo en orden")) ||
                (state == "partial" && !main.WindowTitleText.Contains("cobertura parcial")) ||
                (state is "recycled" or "failed" && !main.SummaryText.Contains("Actividad")))
                throw new InvalidOperationException("La falta de propuestas/inventario no certifica limpieza, organización ni espacio liberado.");
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                RenderHistory((System.Windows.FrameworkElement)window.Content, app,
                    Path.Combine(output, $"outcome-{state}-{theme.ToString().ToLowerInvariant()}.png"), 960, 740);
                var notice = (System.Windows.Controls.Border)window.FindName("OverviewInventoryNotice");
                var content = (System.Windows.FrameworkElement)window.Content;
                var bounds = notice.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(notice.RenderSize));
                if (notice.Visibility != System.Windows.Visibility.Visible || bounds.Left < 0 || bounds.Right > 960 || bounds.Bottom > 740 ||
                    !FindVisuals<System.Windows.Controls.TextBlock>(notice).Any(text => text.Text == main.SafeCtaText))
                    throw new InvalidOperationException("El estado de revisión debe mostrarse en Resumen y caber en la ventana compacta.");
            }
            if (File.ReadAllText(path) != "Contenido de prueba intacto.")
                throw new InvalidOperationException("Las escenas de resultado solo presentan mensajes; no modifican archivos.");
        }
    }

    private sealed class PreviewWindowsFolders(string root) : IWindowsFolderResolver
    {
        public string? Resolve(WindowsFolder folder) => Enum.IsDefined(folder) ? Path.Combine(root, "Windows locations", folder.ToString()) : null;
    }
    private static void RenderWindowsFolderShortcuts(App app, MainViewModel main, MainWindow window, string root, string output)
    {
        var panel = (System.Windows.Controls.StackPanel)window.FindName("WindowsFolderShortcuts");
        var buttons = panel.Children.OfType<System.Windows.Controls.Button>().ToArray();
        var folders = Enum.GetValues<WindowsFolder>();
        if (buttons.Length != 6 || !buttons.Select(button => (WindowsFolder)button.CommandParameter).SequenceEqual(folders) ||
            buttons.Any(button => button.Command != main.SelectWindowsFolderAndScanCommand))
            throw new InvalidOperationException("Deben existir seis accesos reales, ordenados y enlazados a sus ubicaciones de Windows.");
        var scope = main.ScanVM.IncludeSubfolders;
        foreach (var button in buttons)
        {
            var folder = (WindowsFolder)button.CommandParameter;
            var path = Path.Combine(root, "Windows locations", folder.ToString()); Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "Conservar.txt"), "Contenido de prueba que no se modifica.");
            CompleteUiTask(() => ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)button.Command).ExecuteAsync(folder), app);
            CompleteUiTask(() => main.ChangesVM.PendingLoad, app);
            if (main.ScanVM.FolderPath != path || main.CurrentWindowsFolder != folder || main.ScanVM.IncludeSubfolders != scope ||
                main.ScanVM.LastResult?.Files.Count != 1 || File.ReadAllText(Path.Combine(path, "Conservar.txt")) != "Contenido de prueba que no se modifica.")
                throw new InvalidOperationException("Cada acceso debe analizar únicamente su carpeta de prueba y conservar el alcance.");
        }
        main.ActiveSection = "Overview";
        foreach (var width in new[] { 1180, 960 })
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            main.SettingsVM.Theme = theme;
            var content = (System.Windows.FrameworkElement)window.Content;
            RenderHistory(content, app, Path.Combine(output, $"windows-folders-{(width == 960 ? "compact" : "normal")}-{theme.ToString().ToLowerInvariant()}.png"), width, 740);
            var bounds = buttons.Select(button => button.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(button.RenderSize))).ToArray();
            for (var i = 0; i < bounds.Length; i++)
                if (bounds[i].Left < 0 || bounds[i].Right > width || (i > 0 && bounds[i - 1].Right > bounds[i].Left))
                    throw new InvalidOperationException("Los seis accesos deben caber sin solaparse en el ancho mínimo.");
            var chooser = FindVisuals<System.Windows.Controls.Button>(content).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Elegir otra carpeta");
            if (bounds[^1].Right > chooser.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(chooser.RenderSize)).Left)
                throw new InvalidOperationException("Los accesos de Windows no deben invadir las herramientas de la cabecera.");
            if (buttons[^1].Tag is not true || buttons[^1].Background != (System.Windows.Media.Brush)app.Resources["HoverBrush"])
                throw new InvalidOperationException("La ubicación activa debe quedar resaltada.");
        }
    }

    private static void RenderLocalOrganization(App app, MainViewModel main, string root, string output)
    {
        var source = Path.Combine(root, "Factura de abril.pdf");
        var target = Path.Combine(root, "Trabajo", "Facturas", "Factura de abril.pdf");
        var window = new StarvingDisk.Views.LocalOrganizationWindow(root,
            [new OrganizationCandidate(1, "Factura de abril.pdf", source, "Documentos")], 0);
        try
        {
            var proposals = (System.Windows.Controls.ListBox)window.FindName("Proposals");
            var proposal = new OrganizationProposal(source, target, "Agrupar las facturas del proyecto.");
            proposals.ItemsSource = new[] { proposal };
            var review = (System.Windows.Controls.Button)window.FindName("Review");
            if (review.IsEnabled) throw new InvalidOperationException("El plan requiere seleccionar propuestas.");
            proposals.SelectedItems.Add(proposal);
            if (!review.IsEnabled) throw new InvalidOperationException("La propuesta seleccionada debe permitir revisar el movimiento.");
            ((System.Windows.Controls.Expander)window.FindName("Inventory")).IsExpanded = false;
            ((System.Windows.Controls.TextBlock)window.FindName("Status")).Text = "1 destino propuesto · 0 archivos sin propuesta.";
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                var content = (System.Windows.FrameworkElement)window.Content;
                RenderHistory(content, app, Path.Combine(output, $"local-organization-{theme.ToString().ToLowerInvariant()}.png"), 580, 470);
                if (!FindVisuals<System.Windows.Controls.TextBlock>(content).Any(text => text.Text.Contains(target)))
                    throw new InvalidOperationException("La propuesta local debe mostrar el destino exacto.");
            }
        }
        finally { window.Close(); }
    }

    private static void RenderApplicationsReview(App app, MainViewModel main, string root, string output)
    {
        var editor = new ApplicationReviewItem("sample:editor", "Editor de vídeo", "3.2", "Estudio de ejemplo", null, true);
        var notes = new ApplicationReviewItem("Sample.Notes_a1", "Notas", "1.2.0.0", "Oficina de ejemplo", "Sample.Notes_a1", false);
        var history = new ApplicationObservationStore(Path.Combine(root, "application-observations.json"));
        history.Observe([notes with { ObservedRunning = true }], DateTimeOffset.UtcNow.AddDays(-42), CancellationToken.None);
        using var vm = new ApplicationsViewModel(() => new([editor, notes], false), _ => { }, _ => { }, history);
        Task.Run(() => vm.RefreshCommand.ExecuteAsync(null)).GetAwaiter().GetResult();
        vm.Selected = vm.Items.Single(item => item.Registration == notes.Registration);
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            main.SettingsVM.Theme = theme;
            var view = new StarvingDisk.Views.ApplicationsView { DataContext = vm, Margin = new System.Windows.Thickness(18) };
            RenderHistory(view, app, Path.Combine(output, $"applications-{theme.ToString().ToLowerInvariant()}.png"), 730, 490);
            var visible = FindVisuals<System.Windows.Controls.TextBlock>(view).Select(text => text.Text).ToArray();
            if (!visible.Contains(editor.Name) || !visible.Contains(notes.Name) ||
                !visible.Any(text => text.StartsWith("Última detección local", StringComparison.Ordinal)))
                throw new InvalidOperationException("La revisión de aplicaciones debe mostrar el nombre y el estado de uso con datos sintéticos.");
        }
    }

    private static void RenderSettingsRecovery(App app, MainViewModel main, MainWindow window, string output)
    {
        // Last scene: successful replacement deliberately locks this SettingsStore until restart.
        var path = main.SettingsStore.FilePath;
        var backup = File.ReadAllBytes(path);
        File.WriteAllText(path, "{ajustes ilegibles de prueba");
        File.WriteAllText(path + ".bak", "{respaldo ilegible de prueba");
        var settings = main.SettingsVM;
        main.ActiveSection = "Settings";
        settings.SaveProtectionsCommand.Execute(null);
        settings.ReviewSettingsBackupCommand.Execute(null);
        if (!settings.HasPersistenceIssue || settings.HasBackupReview || settings.RestartRequired)
            throw new InvalidOperationException("No se puede preparar un respaldo ilegible.");
        Capture("unavailable", (System.Windows.FrameworkElement)window.FindName("SettingsPersistenceNotice"));
        File.WriteAllBytes(path + ".bak", backup);
        settings.ReviewSettingsBackupCommand.Execute(null);
        if (!settings.HasBackupReview || settings.BackupReviewAcknowledged || settings.RestoreSettingsBackupCommand.CanExecute(null) ||
            settings.BackupReview!.BackupBytes != backup.Length || File.ReadAllText(path) != "{ajustes ilegibles de prueba")
            throw new InvalidOperationException("Revisar debe conservar los archivos y exigir aceptación explícita.");
        var notice = (System.Windows.FrameworkElement)window.FindName("SettingsPersistenceNotice");
        Capture("review", notice);
        settings.DiscardSettingsBackupReviewCommand.Execute(null);
        if (settings.HasBackupReview || settings.BackupReviewAcknowledged || !backup.SequenceEqual(File.ReadAllBytes(path + ".bak")) ||
            File.ReadAllText(path) != "{ajustes ilegibles de prueba")
            throw new InvalidOperationException("Descartar no debe restaurar ni alterar los archivos.");
        Capture("discarded", notice);
        settings.ReviewSettingsBackupCommand.Execute(null);
        var acknowledgment = (System.Windows.Controls.CheckBox)window.FindName("SettingsBackupAcknowledgment");
        acknowledgment.IsChecked = true;
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
        var restore = FindVisuals<System.Windows.Controls.Button>(notice).Single(button => button.Command == settings.RestoreSettingsBackupCommand);
        if (!settings.BackupReviewAcknowledged || !restore.IsEnabled) throw new InvalidOperationException("La aceptación debe habilitar la restauración revisada.");
        restore.Command.Execute(null);
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
        if (!settings.RestartRequired || settings.HasBackupReview || ((System.Windows.Controls.StackPanel)window.FindName("SettingsEditorPanel")).IsEnabled ||
            !backup.SequenceEqual(File.ReadAllBytes(path)) || !backup.SequenceEqual(File.ReadAllBytes(path + ".bak")) ||
            File.ReadAllText(settings.PreservedSettingsPath) != "{ajustes ilegibles de prueba" || main.ActionVM.UndoCommand.CanExecute(null))
            throw new InvalidOperationException("Restaurar debe conservar principal/respaldo, bloquear ediciones y exigir reinicio.");
        Capture("restored", (System.Windows.FrameworkElement)window.FindName("SettingsRestartNotice"));
        if (!backup.SequenceEqual(File.ReadAllBytes(path))) throw new InvalidOperationException("Cambiar apariencia tras recuperar no debe guardar ajustes de la sesión anterior.");

        void Capture(string state, System.Windows.FrameworkElement panel)
        {
            const int width = 960;
            var height = state == "restored" ? 740 : 1100;
            var content = (System.Windows.FrameworkElement)window.Content;
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                    settings.Theme = theme;
                    var capturePath = Path.Combine(output, $"settings-recovery-{state}-{theme.ToString().ToLowerInvariant()}.png");
                    RenderHistory(content, app, capturePath, width, height);
                    for (var ancestor = System.Windows.Media.VisualTreeHelper.GetParent(panel); ancestor is not null; ancestor = System.Windows.Media.VisualTreeHelper.GetParent(ancestor))
                        if (ancestor is System.Windows.Controls.ScrollViewer scroll) { scroll.ScrollToTop(); break; }
                    RenderHistory(content, app, capturePath, width, height);
                    var buttons = FindVisuals<System.Windows.Controls.Button>(panel).Where(button =>
                    {
                        for (System.Windows.DependencyObject? current = button; current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
                        {
                            if (current is System.Windows.UIElement element && element.Visibility != System.Windows.Visibility.Visible) return false;
                            if (ReferenceEquals(current, panel)) return true;
                        }
                        return false;
                    }).ToArray();
                    if (buttons.Any(button => button.TransformToAncestor(content).TransformBounds(new System.Windows.Rect(button.RenderSize)).Bottom > height))
                        throw new InvalidOperationException("Las acciones del panel deben caber en la captura.");
                    if (state == "review" && (buttons.Count(button => button.Command == settings.RestoreSettingsBackupCommand) != 1 ||
                        buttons.Single(button => button.Command == settings.RestoreSettingsBackupCommand).IsEnabled))
                        throw new InvalidOperationException("La confirmación pendiente debe permanecer deshabilitada.");
                    if (state == "restored" && !buttons.Any(button => button.Command == settings.CloseForSettingsRestartCommand && button.IsEnabled))
                        throw new InvalidOperationException("El aviso completo debe ofrecer cerrar la aplicación para reiniciar.");
            }
        }
    }

    private static void RenderSettingsPersistence(App app, MainViewModel main, MainWindow window, string output)
    {
        var path = main.SettingsStore.FilePath;
        var original = File.ReadAllBytes(path);
        var backupPath = path + ".bak";
        var backup = File.Exists(backupPath) ? File.ReadAllBytes(backupPath) : null;
        try
        {
            File.WriteAllText(path, "{ajustes incompletos de prueba");
            main.ActiveSection = "Settings";
            main.SettingsVM.SaveProtectionsCommand.Execute(null);
            if (!main.SettingsVM.HasPersistenceIssue || !main.StatusText.Contains("No se guardó"))
                throw new InvalidOperationException("El fallo de preferencias debe mostrarse sin afirmar que se guardaron.");
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
                RenderHistory((System.Windows.FrameworkElement)window.Content, app, Path.Combine(output, $"settings-save-failed-{theme.ToString().ToLowerInvariant()}.png"), 1180, 820);
                if (((System.Windows.Controls.Border)window.FindName("SettingsPersistenceNotice")).Visibility != System.Windows.Visibility.Visible)
                    throw new InvalidOperationException("El aviso enlazado debe estar visible en Ajustes.");
                var message = FindVisuals<System.Windows.Controls.TextBlock>((System.Windows.Controls.Border)window.FindName("SettingsPersistenceNotice"))
                    .Single(text => text.Text == main.SettingsVM.PersistenceMessage);
                var expected = new System.Windows.Media.FormattedText(message.Text, System.Globalization.CultureInfo.CurrentUICulture,
                    message.FlowDirection, new System.Windows.Media.Typeface(message.FontFamily, message.FontStyle, message.FontWeight, message.FontStretch),
                    message.FontSize, message.Foreground, System.Windows.Media.VisualTreeHelper.GetDpi(message).PixelsPerDip)
                    { MaxTextWidth = Math.Max(1, message.ActualWidth) };
                if (message.ActualHeight + 1 < expected.Height || message.ActualWidth > 608)
                    throw new InvalidOperationException($"El aviso debe ajustarse sin recorte: {message.ActualWidth} × {message.ActualHeight}, {message.Text.Length} caracteres, {message.TextWrapping}.");
            }
            if (File.ReadAllText(path) != "{ajustes incompletos de prueba" ||
                (backup is not null && !backup.SequenceEqual(File.ReadAllBytes(backupPath))))
                throw new InvalidOperationException("Guardar desde la interfaz no debe reemplazar ajustes dañados ni su respaldo.");
        }
        finally { File.WriteAllBytes(path, original); } // Restore only this preview's synthetic settings.
        main.SettingsVM.SaveProtectionsCommand.Execute(null);
        if (main.SettingsVM.HasPersistenceIssue) throw new InvalidOperationException("El reintento tras corregir los ajustes debe retirar el aviso.");
    }

    private static IEnumerable<T> FindVisuals<T>(System.Windows.DependencyObject parent) where T : System.Windows.DependencyObject
    {
        if (parent is T match) yield return match;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in FindVisuals<T>(System.Windows.Media.VisualTreeHelper.GetChild(parent, i))) yield return child;
    }

    private static void RenderHistory(System.Windows.FrameworkElement content, App app, string path, int width = 900, int height = 650)
    {
        content.Measure(new System.Windows.Size(width, height));
        content.Arrange(new System.Windows.Rect(0, 0, width, height));
        content.UpdateLayout();
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var background = new System.Windows.Media.DrawingVisual();
        using (var drawing = background.RenderOpen())
            drawing.DrawRectangle((System.Windows.Media.Brush)app.Resources["BgBrush"], null, new System.Windows.Rect(0, 0, width, height));
        bitmap.Render(background);
        bitmap.Render(content);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }

    private static void RenderFolderActivity(App app, MainViewModel main, string input, string output, FolderActivityMonitor monitor)
    {
        var scan = main.ScanVM;
        var activityInput = Path.Combine(input, "Vigilancia de actividad");
        Directory.CreateDirectory(activityInput);
        scan.SelectFolder(activityInput);
        scan.IncludeSubfolders = false;
        var view = new StarvingDisk.Views.FolderActivityView { DataContext = scan };
        // An unshown Window connects DynamicResources to application palette invalidation.
        var host = new System.Windows.Window { Content = view };
        void Capture(string state)
        {
            foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
            {
                main.SettingsVM.Theme = theme;
                RenderHistory(view, app, Path.Combine(output, $"activity-{state}-{theme.ToString().ToLowerInvariant()}.png"), 760, state == "interrupted" ? 320 : 250);
                var border = (System.Windows.Controls.Border)view.Content;
                if (((System.Windows.Media.SolidColorBrush)border.Background).Color != ((System.Windows.Media.SolidColorBrush)app.Resources["SurfaceAltBrush"]).Color)
                    throw new InvalidOperationException("La captura no refleja la paleta solicitada.");
            }
        }
        Capture("off");
        var toggle = (System.Windows.Controls.CheckBox)view.FindName("WatchToggle");
        toggle.IsChecked = true;
        if (!scan.WatchEnabled || !scan.ActivityStatus.Contains("Vigilando")) throw new InvalidOperationException("La vigilancia enlazada no se activó.");
        Capture("watching");
        var before = scan.LastResult;
        var fixture = Path.Combine(activityInput, "activity-fixture.txt");
        File.WriteAllText(fixture, "Contenido de prueba que la vigilancia no modifica.");
        CompleteUiTask(async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            do { await Task.Delay(30); scan.RefreshActivityStatus(); }
            while (!scan.ActivityStatus.Contains("Hay actividad") && DateTime.UtcNow < deadline);
        }, app);
        if (!scan.ActivityStatus.Contains("Hay actividad") || scan.IsBusy || !ReferenceEquals(before, scan.LastResult))
            throw new InvalidOperationException("El aviso no llegó o inició un análisis automático.");
        Capture("pending");
        var refresh = (System.Windows.Controls.Button)view.FindName("RefreshActivity");
        if (refresh.Command != scan.RefreshActivityCommand || !refresh.Command.CanExecute(null))
            throw new InvalidOperationException("El acceso de actualización manual no está enlazado o habilitado.");
        scan.IsBusy = true;
        if (refresh.Command.CanExecute(null)) throw new InvalidOperationException("El aviso permite analizar durante otro trabajo.");
        scan.IsBusy = false;
        CompleteUiTask(() => scan.RefreshActivityCommand.ExecuteAsync(null), app);
        CompleteUiTask(() => main.ChangesVM.PendingLoad, app);
        if (scan.LastResult is not { IsPartial: false } result || !result.Files.Any(file => file.FullPath == fixture) ||
            File.ReadAllText(fixture) != "Contenido de prueba que la vigilancia no modifica.")
            throw new InvalidOperationException("La actualización manual no produjo el inventario completo o alteró el archivo original.");
        File.WriteAllText(Path.Combine(activityInput, "desktop.ini"), "Configuración propia de la prueba: omisión protegida.");
        CompleteUiTask(async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            do { await Task.Delay(30); scan.RefreshActivityStatus(); }
            while (!scan.ActivityNeedsReview && DateTime.UtcNow < deadline);
        }, app);
        CompleteUiTask(() => scan.RefreshActivityCommand.ExecuteAsync(null), app);
        CompleteUiTask(() => main.ChangesVM.PendingLoad, app);
        if (scan.LastResult is not { IsPartial: true } || scan.ActivityReviewState != FolderActivityReviewState.Incomplete ||
            !scan.ActivityNeedsReview || !refresh.Command.CanExecute(null)) throw new InvalidOperationException("Un análisis parcial real ocultó la revisión pendiente.");
        Capture("incomplete");
        // Controlled delivery through the same path as FileSystemWatcher.Error, not a forced native buffer overflow.
        var interruptedResult = scan.LastResult;
        monitor.Signal(monitor.Checkpoint().Session, true); scan.RefreshActivityStatus();
        var restart = (System.Windows.Controls.Button)view.FindName("RestartActivity");
        if (restart.Command != scan.RestartActivityCommand || !restart.Command.CanExecute(null) ||
            restart.Visibility != System.Windows.Visibility.Visible)
            throw new InvalidOperationException("La reactivación de vigilancia no está conectada.");
        Capture("interrupted");
        scan.IsBusy = true;
        if (restart.Command.CanExecute(null)) throw new InvalidOperationException("Se permite reactivar durante otro trabajo.");
        scan.IsBusy = false;
        restart.Command.Execute(null);
        if (scan.ActivityReviewState != FolderActivityReviewState.Reconnected || !scan.ActivityNeedsReview ||
            !ReferenceEquals(interruptedResult, scan.LastResult) || scan.IsBusy || restart.Command.CanExecute(null))
            throw new InvalidOperationException("Reactivar ocultó el intervalo sin avisos o inició un análisis.");
        Capture("reconnected");
        scan.IncludeSubfolders = true;
        if (scan.WatchEnabled || toggle.IsChecked == true) throw new InvalidOperationException("Cambiar el alcance no desactivó la vigilancia.");
        host.Close();
    }

    private static void CompleteUiTask(Func<Task> action, App app)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        try
        {
            var task = action();
            if (!task.IsCompleted)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                _ = task.ContinueWith(_ => app.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
