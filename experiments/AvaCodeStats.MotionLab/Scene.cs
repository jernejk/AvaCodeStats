using System.Numerics;

namespace AvaCodeStats.MotionLab;

// Design coordinates are DIPs. Every layer transforms around its own local origin.
internal readonly record struct Pose(float X, float Y, float Scale = 1, float Degrees = 0, float Alpha = 1,
    bool Hidden = false)
{
    public Vector3 Offset => new(X, Y, 0);
    public float Opacity => Hidden ? 0 : Alpha;
}

// A mark is centred at X,Y. An ellipse can also be a hollow ring.
internal readonly record struct Mark(float X, float Y, float Width, float Height, uint Color,
    float Radius = 0, bool Ellipse = false, float Stroke = 0, uint? Edge = null, float Degrees = 0);

internal sealed record Layer(Func<float, Pose> At, Mark[] Marks, params Layer[] Children)
{
    public Globe? Body { get; init; }
}

internal sealed record Scene(string Id, string Title, string Detail, float Seconds, Layer[] Layers)
{
    public const int Width = 900, Height = 520;
    public TimeSpan Duration => TimeSpan.FromSeconds(Seconds);

    // The two renderers receive identical samples and interpolate linearly between them.
    public IEnumerable<(float Progress, Pose Value)> Keys(Layer layer)
    {
        int n = (int)MathF.Ceiling(Seconds * 30);
        Pose previous = layer.At(0);
        yield return (0, previous);
        var before = previous;
        for (int i = 1; i <= n; i++)
        {
            float progress = i / (float)n;
            var current = layer.At(Seconds * progress);
            // Keep both ends of a hold. Dots in a reset ring only change for 80 ms.
            // Keep the two sides of a depth switch, skip motion inside an invisible pass.
            if (i > 1 && (previous != before || previous != current) &&
                !(before.Hidden && previous.Hidden && current.Hidden))
                yield return ((i - 1) / (float)n, previous);
            before = previous;
            previous = current;
        }
        yield return (1, previous);
    }

    public Scene Still() => this with { Id = "still", Layers = [], Seconds = 3.8f };
}
