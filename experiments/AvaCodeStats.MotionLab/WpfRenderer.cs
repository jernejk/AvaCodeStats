using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static AvaCodeStats.MotionLab.Board;

namespace AvaCodeStats.MotionLab;

internal static class WpfRenderer
{
    // Supplying a time produces a deterministic still without starting any clocks.
    public static void Draw(DrawingGroup group, Scene scene, float? at = null, PlaybackSignals? signals = null)
    {
        group.Children.Clear();
        foreach (var layer in scene.Layers) group.Children.Add(Build(layer, scene, at, signals));
    }

    static DrawingGroup Build(Layer layer, Scene scene, float? at, PlaybackSignals? signals)
    {
        var pose = layer.At(at ?? 0);
        var scale = new ScaleTransform(pose.Scale, pose.Scale);
        var turn = new RotateTransform(pose.Degrees);
        var move = new TranslateTransform(pose.X, pose.Y);
        var group = new DrawingGroup
        {
            Transform = new TransformGroup { Children = { scale, turn, move } },
            Opacity = pose.Opacity
        };
        foreach (var m in layer.Marks)
        {
            var rect = new Rect(m.X - m.Width / 2, m.Y - m.Height / 2, m.Width, m.Height);
            Geometry geometry = m.Ellipse ? new EllipseGeometry(rect) : new RectangleGeometry(rect, m.Radius, m.Radius);
            if (m.Degrees != 0) geometry.Transform = new RotateTransform(m.Degrees, m.X, m.Y);
            Brush paint = m.Edge is uint edge
                ? new RadialGradientBrush(ColorOf(m.Color), ColorOf(edge)) { GradientOrigin = new(.32, .26) }
                : new SolidColorBrush(ColorOf(m.Color));
            var drawing = m.Stroke > 0 ? new GeometryDrawing(null, new Pen(paint, m.Stroke), geometry)
                : new GeometryDrawing(paint, null, geometry);
            drawing.Freeze();
            group.Children.Add(drawing);
        }
        foreach (var child in layer.Children) group.Children.Add(Build(child, scene, at, signals));
        if (at.HasValue) return group;

        var keys = scene.Keys(layer).ToArray();
        void Animate(Animatable target, DependencyProperty property, Func<Pose, float> get)
        {
            if (keys.All(k => get(k.Value) == get(pose))) return;
            var animation = new DoubleAnimationUsingKeyFrames { Duration = scene.Duration };
            var previous = pose;
            foreach (var (progress, value) in keys)
            {
                var time = KeyTime.FromPercent(progress);
                animation.KeyFrames.Add(property == DrawingGroup.OpacityProperty && value.Hidden != previous.Hidden
                    ? new DiscreteDoubleKeyFrame(get(value), time)
                    : new LinearDoubleKeyFrame(get(value), time));
                previous = value;
            }
            signals?.ObserveClock(animation);
            animation.Freeze();
            target.BeginAnimation(property, animation);
        }
        Animate(move, TranslateTransform.XProperty, p => p.X);
        Animate(move, TranslateTransform.YProperty, p => p.Y);
        Animate(scale, ScaleTransform.ScaleXProperty, p => p.Scale);
        Animate(scale, ScaleTransform.ScaleYProperty, p => p.Scale);
        Animate(turn, RotateTransform.AngleProperty, p => p.Degrees);
        Animate(group, DrawingGroup.OpacityProperty, p => p.Opacity);
        return group;
    }
}
