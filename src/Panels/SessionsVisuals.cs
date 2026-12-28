using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GTAOptimazer;

/// <summary>Пунктирная рамка с цветом и скруглением из текущей темы.</summary>
public sealed class DashedFrame : Decorator
{
    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(DashedFrame),
        new FrameworkPropertyMetadata(new Thickness(16), FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty StrokeKeyProperty = DependencyProperty.Register(nameof(StrokeKey), typeof(string), typeof(DashedFrame),
        new FrameworkPropertyMetadata("LineStrong", FrameworkPropertyMetadataOptions.AffectsRender));
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    public string StrokeKey { get => (string)GetValue(StrokeKeyProperty); set => SetValue(StrokeKeyProperty, value); }

    protected override Size MeasureOverride(Size c)
    {
        var p = Padding;
        if (Child == null) return new Size(p.Left + p.Right, p.Top + p.Bottom);
        Child.Measure(new Size(Math.Max(0, c.Width - p.Left - p.Right), Math.Max(0, c.Height - p.Top - p.Bottom)));
        return new Size(Child.DesiredSize.Width + p.Left + p.Right, Child.DesiredSize.Height + p.Top + p.Bottom);
    }

    protected override Size ArrangeOverride(Size s)
    {
        var p = Padding;
        Child?.Arrange(new Rect(p.Left, p.Top, Math.Max(0, s.Width - p.Left - p.Right), Math.Max(0, s.Height - p.Top - p.Bottom)));
        return s;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        double r = TryFindResource("CardCorner") is CornerRadius corners ? corners.TopLeft : 0;
        if (w < 2 || h < 2) return;
        var pen = new Pen(TryFindResource(StrokeKey) as Brush ?? Brushes.Gray, 1) { DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0) };
        dc.DrawRoundedRectangle(null, pen, new Rect(0.5, 0.5, w - 1, h - 1), r, r);
    }
}
