using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace StarvingDisk.Presentation;

/// <summary>Short, event-driven transitions. Both the app preference and Windows can disable them.</summary>
public static class Motion
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(Motion),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits, OnEnabledChanged));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.RegisterAttached("Interactive", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnInteractiveChanged));
    public static bool GetInteractive(DependencyObject d) => (bool)d.GetValue(InteractiveProperty);
    public static void SetInteractive(DependencyObject d, bool value) => d.SetValue(InteractiveProperty, value);

    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached("Enter", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnEnterChanged));
    public static bool GetEnter(DependencyObject d) => (bool)d.GetValue(EnterProperty);
    public static void SetEnter(DependencyObject d, bool value) => d.SetValue(EnterProperty, value);

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(State), typeof(Motion));
    private sealed class State
    {
        public ScaleTransform Scale { get; } = new(1, 1);
        public TranslateTransform Offset { get; } = new();
    }

    private static State Prepare(FrameworkElement element)
    {
        if (element.GetValue(StateProperty) is State existing) return existing;
        var state = new State();
        var group = new TransformGroup();
        group.Children.Add(state.Scale);
        group.Children.Add(state.Offset);
        element.RenderTransform = group;
        element.RenderTransformOrigin = new Point(.5, .5);
        element.SetValue(StateProperty, state);
        return state;
    }

    private static bool CanAnimate(FrameworkElement element) => GetEnabled(element) && SystemParameters.ClientAreaAnimation && element.IsVisible;

    private static void OnInteractiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if ((bool)e.NewValue)
        {
            Prepare(element);
            element.MouseEnter += Hover;
            element.MouseLeave += Leave;
            element.PreviewMouseLeftButtonDown += Press;
            element.PreviewMouseLeftButtonUp += Release;
        }
        else
        {
            element.MouseEnter -= Hover;
            element.MouseLeave -= Leave;
            element.PreviewMouseLeftButtonDown -= Press;
            element.PreviewMouseLeftButtonUp -= Release;
            Reset(element);
        }
    }

    private static void Hover(object sender, MouseEventArgs e) => Scale((FrameworkElement)sender, 1.025);
    private static void Leave(object sender, MouseEventArgs e) => Scale((FrameworkElement)sender, 1);
    private static void Press(object sender, MouseButtonEventArgs e) => Scale((FrameworkElement)sender, .96);
    private static void Release(object sender, MouseButtonEventArgs e) => Scale((FrameworkElement)sender, 1.025);
    private static void Scale(FrameworkElement element, double value)
    {
        if (!element.IsEnabled) return;
        var state = Prepare(element);
        if (!CanAnimate(element)) { Reset(element); return; }
        state.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Animate(value, 110));
        state.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Animate(value, 110));
    }

    private static DoubleAnimation Animate(double to, int ms) => new(to, TimeSpan.FromMilliseconds(ms))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if ((bool)e.NewValue)
        {
            Prepare(element);
            element.Loaded += EnterLoaded;
            element.IsVisibleChanged += EnterVisible;
        }
        else
        {
            element.Loaded -= EnterLoaded;
            element.IsVisibleChanged -= EnterVisible;
            Reset(element);
        }
    }
    private static void EnterLoaded(object sender, RoutedEventArgs e) => Show((FrameworkElement)sender);
    private static void EnterVisible(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue) Show((FrameworkElement)sender);
        else Reset((FrameworkElement)sender);
    }
    private static void Show(FrameworkElement element)
    {
        if (!CanAnimate(element)) { Reset(element); return; }
        var state = Prepare(element);
        var fade = Animate(1, 170); fade.From = 0;
        var slide = Animate(0, 210); slide.From = 8;
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        state.Offset.BeginAnimation(TranslateTransform.YProperty, slide);
    }
    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue && d is FrameworkElement element) Reset(element);
    }
    private static void Reset(FrameworkElement element)
    {
        if (element.GetValue(StateProperty) is not State state) return;
        element.BeginAnimation(UIElement.OpacityProperty, null);
        state.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        state.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        state.Offset.BeginAnimation(TranslateTransform.YProperty, null);
    }
}
