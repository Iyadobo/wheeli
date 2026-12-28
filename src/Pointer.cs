using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

/// The wheel's own cursor: a dot while resting in the middle, an arrowhead that turns
/// to face outward once you head for a segment. It tucks away while over a logo.
sealed class Pointer : Canvas
{
    readonly SolidColorBrush fill = new(Colors.White), outline = new(Colors.Black);
    readonly TranslateTransform place = new();
    readonly RotateTransform turn = new();
    readonly UIElement dot, arrow;
    UIElement? shown;

    public Pointer()
    {
        Width = Height = 0;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        IsHitTestVisible = false;
        RenderTransform = place;
        dot = Shape("M-5,0 A5,5 0 1 1 5,0 A5,5 0 1 1 -5,0 Z");
        arrow = Shape("M0,-12 L8.5,9 L0,5 L-8.5,9 Z");
        arrow.RenderTransform = turn;
        Children.Add(dot);
        Children.Add(arrow);
        dot.Opacity = arrow.Opacity = 0;
    }

    Path Shape(string data) => new()
        { Data = Geometry.Parse(data), Fill = fill, Stroke = outline, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };

    /// Angle is in degrees clockwise from straight up.
    public void Move(double x, double y, double angle, bool aim, bool onLight, bool onLogo)
    {
        (place.X, place.Y, turn.Angle) = (x, y, angle);
        fill.Color = onLight ? Colors.Black : Colors.White;
        outline.Color = onLight ? Colors.White : Colors.Black;
        var next = onLogo ? null : aim ? arrow : dot;
        if (next == shown) return;
        shown = next;
        Show(dot, next == dot);
        Show(arrow, next == arrow);
    }

    /// Back to the dot at once, so a new wheel never opens with the last one's arrow fading out.
    public void Reset()
    {
        dot.BeginAnimation(OpacityProperty, null);
        arrow.BeginAnimation(OpacityProperty, null);
        (dot.Opacity, arrow.Opacity, shown) = (1, 0, dot);
    }

    static void Show(UIElement part, bool on) =>
        part.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(70)));
}
