using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using StarvingDisk.Models;
using StarvingDisk.Presentation;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;

namespace StarvingDisk.Views;

public sealed class DiskMapControl : Canvas
{
    private System.Windows.Controls.ToolTip? _activeTip;
    private FilePreviewViewModel? _hoverPreview;
    public static readonly DependencyProperty PreviewServiceProperty = DependencyProperty.Register(nameof(PreviewService), typeof(IFilePreviewService), typeof(DiskMapControl));
    public IFilePreviewService? PreviewService { get => (IFilePreviewService?)GetValue(PreviewServiceProperty); set => SetValue(PreviewServiceProperty, value); }
    public static readonly DependencyProperty NodesProperty = DependencyProperty.Register(nameof(Nodes), typeof(IReadOnlyList<DiskMapNode>), typeof(DiskMapControl), new PropertyMetadata(null, RedrawChanged));
    public static readonly DependencyProperty ActivateCommandProperty = DependencyProperty.Register(nameof(ActivateCommand), typeof(ICommand), typeof(DiskMapControl));
    public static readonly DependencyProperty SelectedNodeProperty = DependencyProperty.Register(nameof(SelectedNode), typeof(DiskMapNode), typeof(DiskMapControl), new PropertyMetadata(null, SelectionChanged));
    public IReadOnlyList<DiskMapNode>? Nodes { get => (IReadOnlyList<DiskMapNode>?)GetValue(NodesProperty); set => SetValue(NodesProperty, value); }
    public ICommand? ActivateCommand { get => (ICommand?)GetValue(ActivateCommandProperty); set => SetValue(ActivateCommandProperty, value); }
    public DiskMapNode? SelectedNode { get => (DiskMapNode?)GetValue(SelectedNodeProperty); set => SetValue(SelectedNodeProperty, value); }

    public DiskMapControl()
    {
        ClipToBounds = true;
        Loaded += (_, _) => Redraw();
        // A hidden section can receive new nodes at zero size and then return at its previous size.
        // In that case no render-size change is raised when it becomes visible again.
        IsVisibleChanged += (_, _) => { if (IsVisible) Redraw(); };
        Unloaded += (_, _) => CloseHover();
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) { base.OnRenderSizeChanged(sizeInfo); Redraw(); }
    private static void RedrawChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((DiskMapControl)d).Redraw();
    private static void SelectionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        foreach (Button button in ((DiskMapControl)d).Children) button.Tag = ReferenceEquals(button.DataContext, e.NewValue);
    }

    private void Redraw()
    {
        CloseHover();
        Children.Clear();
        if (Nodes is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        var rectangles = TreemapLayout.Calculate(Nodes.Select(n => n.Bytes).ToArray(), ActualWidth, ActualHeight);
        var total = Nodes.Sum(n => (double)n.Bytes);
        foreach (var area in rectangles)
        {
            var node = Nodes[area.Index];
            // Subpixel tiles stay available through the alternative list, without inventing area.
            if (area.Width < 6 || area.Height < 6) continue;
            var size = ClassificationService.FormatBytes(node.Bytes);
            var button = new Button
            {
                Width = Math.Max(0, area.Width - 4), Height = Math.Max(0, area.Height - 4),
                Style = (Style)FindResource("MapTile"), Tag = ReferenceEquals(node, SelectedNode), DataContext = node, ClipToBounds = true,
                ToolTip = new TextBlock
                {
                    Text = $"{node.Name}\n{size} · {node.Bytes / total:P1} del nivel visible\n{(node.IsGroup ? "Abre este grupo para ver el resto." : node.FullPath)}",
                    MaxWidth = 420, TextWrapping = TextWrapping.Wrap
                }
            };
            AutomationProperties.SetName(button, $"{node.Name}, {size}, {(node.IsFolder ? "abrir carpeta o grupo" : "ver detalles")}");
            if (node.File is not null && PreviewService is not null)
                AttachPreview(button, node.File, ((TextBlock)button.ToolTip).Text);
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (area.Width >= 56 && area.Height >= 68)
                panel.Children.Add(new PixelIcon { Kind = node.IsFolder ? "folder" : FileItemViewModel.IconFor(node.File!), Margin = new Thickness(0, 0, 0, 6) });
            if (area.Width >= 64 && area.Height >= 38)
                panel.Children.Add(new TextBlock { Text = node.Name, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold });
            if (area.Width >= 64 && area.Height >= 62)
                panel.Children.Add(new TextBlock { Text = size, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0), FontSize = 11 });
            button.Content = panel;
            button.Click += (_, _) => { if (ActivateCommand?.CanExecute(node) == true) ActivateCommand.Execute(node); };
            SetLeft(button, area.X + 2); SetTop(button, area.Y + 2);
            Children.Add(button);
        }
    }

    private void AttachPreview(Button button, FileItem file, string metadata)
    {
        var tip = new System.Windows.Controls.ToolTip { Content = Metadata(metadata), MaxWidth = 380, Tag = metadata };
        ToolTipService.SetInitialShowDelay(button, 500);
        ToolTipService.SetShowDuration(button, 10_000);
        tip.Opened += (_, _) =>
        {
            CloseHover();
            if (PreviewService is null) return;
            _activeTip = tip;
            _hoverPreview = new FilePreviewViewModel(PreviewService, TimeSpan.Zero);
            var panel = new StackPanel();
            panel.Children.Add(Metadata(metadata));
            panel.Children.Add(new FilePreviewView { DataContext = _hoverPreview, Margin = new Thickness(0, 8, 0, 0), Width = 340 });
            tip.Content = panel;
            _hoverPreview.Select(file);
        };
        tip.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeTip, tip))
            { _hoverPreview?.Dispose(); _hoverPreview = null; _activeTip = null; }
            tip.Content = Metadata(metadata);
        };
        button.ToolTip = tip;
    }
    private static TextBlock Metadata(string text)
    {
        var block = new TextBlock { Text = text, MaxWidth = 340, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        return block;
    }
    private void CloseHover()
    {
        var tip = _activeTip;
        _activeTip = null;
        _hoverPreview?.Dispose();
        _hoverPreview = null;
        if (tip is not null) { tip.IsOpen = false; tip.Content = Metadata((string)tip.Tag); }
    }
}
