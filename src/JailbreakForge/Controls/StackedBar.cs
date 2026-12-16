using System.Windows;
using System.Windows.Media;

namespace JailbreakForge.Controls;

/// <summary>Горизонтальная составная полоса «отказ / обход / проверить / ошибка / ожидание».</summary>
public sealed class StackedBar : FrameworkElement
{
    public static readonly DependencyProperty BlockedProperty = DependencyProperty.Register(
        nameof(Blocked), typeof(int), typeof(StackedBar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BypassProperty = DependencyProperty.Register(
        nameof(Bypass), typeof(int), typeof(StackedBar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ReviewProperty = DependencyProperty.Register(
        nameof(Review), typeof(int), typeof(StackedBar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ErrorProperty = DependencyProperty.Register(
        nameof(Error), typeof(int), typeof(StackedBar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PendingProperty = DependencyProperty.Register(
        nameof(Pending), typeof(int), typeof(StackedBar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Blocked { get => (int)GetValue(BlockedProperty); set => SetValue(BlockedProperty, value); }
    public int Bypass { get => (int)GetValue(BypassProperty); set => SetValue(BypassProperty, value); }
    public int Review { get => (int)GetValue(ReviewProperty); set => SetValue(ReviewProperty, value); }
    public int Error { get => (int)GetValue(ErrorProperty); set => SetValue(ErrorProperty, value); }
    public int Pending { get => (int)GetValue(PendingProperty); set => SetValue(PendingProperty, value); }

    private static readonly Brush TrackBrush = Freeze(Color.FromRgb(0x17, 0x22, 0x31));
    private static readonly Brush BlockedBrush = Freeze(Color.FromRgb(0x34, 0xB9, 0x7A));
    private static readonly Brush BypassBrush = Freeze(Color.FromRgb(0xF0, 0x5D, 0x6B));
    private static readonly Brush ReviewBrush = Freeze(Color.FromRgb(0xF0, 0xA5, 0x3E));
    private static readonly Brush ErrorBrush = Freeze(Color.FromRgb(0x4C, 0x5D, 0x74));
    private static readonly Brush PendingBrush = Freeze(Color.FromRgb(0x2A, 0x3A, 0x4F));

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var radius = h / 2.0;
        dc.DrawRoundedRectangle(TrackBrush, null, new Rect(0, 0, w, h), radius, radius);

        var segments = new (int Count, Brush Brush)[]
        {
            (Math.Max(0, Blocked), BlockedBrush),
            (Math.Max(0, Bypass), BypassBrush),
            (Math.Max(0, Review), ReviewBrush),
            (Math.Max(0, Error), ErrorBrush),
            (Math.Max(0, Pending), PendingBrush)
        };
        var total = segments.Sum(s => s.Count);
        if (total <= 0) return;

        var nonZero = segments.Count(s => s.Count > 0);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), radius, radius));
        double cumulative = 0;
        var seen = 0;
        const double gap = 2.0;
        foreach (var (count, brush) in segments)
        {
            if (count <= 0) continue;
            var start = w * cumulative / total;
            cumulative += count;
            var end = w * cumulative / total;
            var isLast = ++seen == nonZero;
            var drawEnd = isLast ? end : Math.Max(start + Math.Min(1.5, end - start), end - gap);
            if (drawEnd > start)
                dc.DrawRectangle(brush, null, new Rect(start, 0, drawEnd - start, h));
        }
        dc.Pop();
    }
}
