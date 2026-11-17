using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using UserControl = System.Windows.Controls.UserControl;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace StarvingDisk.Views;

public partial class DonutChartControl : UserControl
{
    public static readonly DependencyProperty DocumentsCountProperty =
        DependencyProperty.Register(nameof(DocumentsCount), typeof(int), typeof(DonutChartControl),
            new PropertyMetadata(0, OnDataChanged));

    public static readonly DependencyProperty MediaCountProperty =
        DependencyProperty.Register(nameof(MediaCount), typeof(int), typeof(DonutChartControl),
            new PropertyMetadata(0, OnDataChanged));

    public static readonly DependencyProperty InstallersCountProperty =
        DependencyProperty.Register(nameof(InstallersCount), typeof(int), typeof(DonutChartControl),
            new PropertyMetadata(0, OnDataChanged));

    public static readonly DependencyProperty ArchivesCountProperty =
        DependencyProperty.Register(nameof(ArchivesCount), typeof(int), typeof(DonutChartControl),
            new PropertyMetadata(0, OnDataChanged));

    public static readonly DependencyProperty TotalCountProperty =
        DependencyProperty.Register(nameof(TotalCount), typeof(int), typeof(DonutChartControl),
            new PropertyMetadata(0, OnDataChanged));

    public static readonly DependencyProperty IsScanningProperty =
        DependencyProperty.Register(nameof(IsScanning), typeof(bool), typeof(DonutChartControl),
            new PropertyMetadata(false, OnDataChanged));

    public int DocumentsCount
    {
        get => (int)GetValue(DocumentsCountProperty);
        set => SetValue(DocumentsCountProperty, value);
    }

    public int MediaCount
    {
        get => (int)GetValue(MediaCountProperty);
        set => SetValue(MediaCountProperty, value);
    }

    public int InstallersCount
    {
        get => (int)GetValue(InstallersCountProperty);
        set => SetValue(InstallersCountProperty, value);
    }

    public int ArchivesCount
    {
        get => (int)GetValue(ArchivesCountProperty);
        set => SetValue(ArchivesCountProperty, value);
    }

    public int TotalCount
    {
        get => (int)GetValue(TotalCountProperty);
        set => SetValue(TotalCountProperty, value);
    }

    public bool IsScanning
    {
        get => (bool)GetValue(IsScanningProperty);
        set => SetValue(IsScanningProperty, value);
    }

    public DonutChartControl()
    {
        InitializeComponent();
        Loaded += (_, _) => Redraw();
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DonutChartControl control)
        {
            control.Redraw();
        }
    }

    private void Redraw()
    {
        if (ChartCanvas == null) return;
        ChartCanvas.Children.Clear();

        var displayTotal = TotalCount > 0 ? TotalCount : (DocumentsCount + MediaCount + InstallersCount + ArchivesCount);
        TotalTextBlock.Text = displayTotal.ToString();

        const double centerX = 130;
        const double centerY = 130;
        const double radius = 95;
        const double strokeThickness = 16;

        if (displayTotal <= 0)
        {
            if (IsScanning)
            {
                var scanPath = CreateArc(centerX, centerY, radius, -90, 180, strokeThickness,
                    new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
                    Color.FromRgb(0x38, 0xBD, 0xF8));
                ChartCanvas.Children.Add(scanPath);
            }
            return;
        }

        var segments = new List<(string Name, int Count, Brush StrokeBrush, Color GlowColor)>
        {
            ("Documents", DocumentsCount, CreateGradient(Color.FromRgb(0x38, 0xBD, 0xF8), Color.FromRgb(0x25, 0x63, 0xEB)), Color.FromRgb(0x38, 0xBD, 0xF8)),
            ("Media", MediaCount, CreateGradient(Color.FromRgb(0xC0, 0x84, 0xFC), Color.FromRgb(0x8B, 0x5C, 0xF6)), Color.FromRgb(0x8B, 0x5C, 0xF6)),
            ("Installers", InstallersCount, CreateGradient(Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0xF5, 0x9E, 0x0B)), Color.FromRgb(0xF5, 0x9E, 0x0B)),
            ("Archives", ArchivesCount, CreateGradient(Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0x10, 0xB9, 0x81)), Color.FromRgb(0x10, 0xB9, 0x81))
        };

        var activeSegments = segments.Where(s => s.Count > 0).ToList();
        if (activeSegments.Count == 0) return;

        if (activeSegments.Count == 1)
        {
            var single = activeSegments[0];
            var path = CreateArc(centerX, centerY, radius, -90, 269.9, strokeThickness, single.StrokeBrush, single.GlowColor);
            ChartCanvas.Children.Add(path);
            return;
        }

        const double gapDegrees = 10;
        var totalGapDegrees = activeSegments.Count * gapDegrees;
        var availableDegrees = 360 - totalGapDegrees;

        double currentAngle = -90; // Empezar arriba

        foreach (var seg in activeSegments)
        {
            var fraction = (double)seg.Count / displayTotal;
            var sweep = Math.Max(12, fraction * availableDegrees);

            var startAngle = currentAngle + (gapDegrees / 2.0);
            var endAngle = startAngle + sweep;

            var path = CreateArc(centerX, centerY, radius, startAngle, endAngle, strokeThickness, seg.StrokeBrush, seg.GlowColor);
            ChartCanvas.Children.Add(path);

            currentAngle += sweep + gapDegrees;
        }
    }

    private static Brush CreateGradient(Color c1, Color c2)
    {
        return new LinearGradientBrush(c1, c2, new Point(0, 0), new Point(1, 1));
    }

    private static Path CreateArc(double cx, double cy, double r, double startAngle, double endAngle, double strokeThickness, Brush brush, Color glowColor)
    {
        var startRad = startAngle * Math.PI / 180.0;
        var endRad = endAngle * Math.PI / 180.0;

        var startX = cx + r * Math.Cos(startRad);
        var startY = cy + r * Math.Sin(startRad);

        var endX = cx + r * Math.Cos(endRad);
        var endY = cy + r * Math.Sin(endRad);

        var isLargeArc = (endAngle - startAngle) > 180.0;

        var figure = new PathFigure
        {
            StartPoint = new Point(startX, startY),
            IsClosed = false
        };

        figure.Segments.Add(new ArcSegment
        {
            Point = new Point(endX, endY),
            Size = new Size(r, r),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = isLargeArc
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        var path = new Path
        {
            Data = geometry,
            Stroke = brush,
            StrokeThickness = strokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Effect = new DropShadowEffect
            {
                Color = glowColor,
                BlurRadius = 14,
                ShadowDepth = 0,
                Opacity = 0.55
            }
        };

        return path;
    }
}
