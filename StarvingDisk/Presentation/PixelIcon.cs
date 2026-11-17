using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Concurrent;
using Image = System.Windows.Controls.Image;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;

namespace StarvingDisk.Presentation;

public sealed class PixelIcon : Image
{
    private static readonly ConcurrentDictionary<string, ImageSource> Images = new(StringComparer.Ordinal);
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(PixelIcon), new PropertyMetadata("disk", OnKindChanged));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public PixelIcon()
    {
        Width = Height = 32;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        SetIcon("disk");
    }

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((PixelIcon)d).SetIcon(e.NewValue as string ?? "documents");
    private void SetIcon(string kind) => Source = Images.GetOrAdd(kind, name =>
    {
        if (name == "music")
        {
            // Extend the existing pixel icon vocabulary with a code-native musical note.
            var drawing = new DrawingGroup();
            using (var pen = drawing.Open())
            {
                var dark = new SolidColorBrush(Color.FromRgb(99, 82, 164));
                var light = new SolidColorBrush(Color.FromRgb(190, 166, 255));
                pen.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
                pen.DrawRectangle(dark, null, new Rect(12, 5, 15, 5));
                pen.DrawRectangle(light, null, new Rect(13, 5, 13, 2));
                pen.DrawRectangle(dark, null, new Rect(12, 9, 4, 15));
                pen.DrawRectangle(dark, null, new Rect(23, 8, 4, 13));
                pen.DrawRectangle(dark, null, new Rect(5, 22, 11, 6));
                pen.DrawRectangle(light, null, new Rect(6, 22, 7, 3));
                pen.DrawRectangle(dark, null, new Rect(17, 19, 10, 6));
                pen.DrawRectangle(light, null, new Rect(18, 19, 6, 3));
            }
            var note = new DrawingImage(drawing); note.Freeze(); return note;
        }
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri($"pack://application:,,,/StarvingDisk;component/Assets/Icons/{name}.png");
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    });
}
