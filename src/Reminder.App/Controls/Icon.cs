using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Reminder.App.Controls;

/// <summary>
/// Draws one of the design's icons: a geometry on a 24 x 24 grid, stroked with round caps (or filled), scaled to the control size.
/// The stroke width is in grid units, so it scales with the icon exactly like the design's SVGs.
/// </summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Icon, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Icon, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<double> StrokeWidthProperty = AvaloniaProperty.Register<Icon, double>(nameof(StrokeWidth), 2);

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, StrokeProperty, FillProperty, StrokeWidthProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<Icon>(false);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double StrokeWidth { get => GetValue(StrokeWidthProperty); set => SetValue(StrokeWidthProperty, value); }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsNaN(Width) ? 16 : Width, double.IsNaN(Height) ? 16 : Height);

    public override void Render(DrawingContext context)
    {
        if (Data is null) return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24.0;
        var pen = Stroke is null ? null : new Pen(Stroke, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            context.DrawGeometry(Fill, pen, Data);
    }
}
