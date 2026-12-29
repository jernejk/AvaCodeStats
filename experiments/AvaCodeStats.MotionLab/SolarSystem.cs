using static System.MathF;

namespace AvaCodeStats.MotionLab;

internal enum Globe { Sol, Terra, Luna, Astra }

// All projected distances are in DIPs. The same plane drives the path rings,
// body positions, perspective and draw order. Screen Y grows downwards.
internal sealed class SolarSystem(params Globe[] order)
{
    public const float Inner = 190, Outer = Inner * 343 / 255, Tilt = -.16f, Flatten = .32f;
    public const float TerraRadius = 38, LunaRadius = 14, AstraRadius = 41;
    public const float CentreX = 450, CentreY = 211;
    const float Satellite = Inner * 98 / 255;

    public bool Group => order.Length > 1;
    public bool Paired { get; } = order.Contains(Globe.Terra) && order.Contains(Globe.Luna);

    internal readonly record struct Projection(float X, float Y, float Depth, float Radius);

    static float Perspective(float depth) => 1 / (1 - .155f * depth);

    public Projection At(Globe body, float seconds)
    {
        bool moon = body == Globe.Luna && Paired;
        float start = .18f * Array.IndexOf(order, moon ? Globe.Terra : body) + (moon ? .22f : 0);
        float p = Math.Clamp((seconds - start) / .8f, 0, 1);
        float arrival = moon ? 1 - Pow(1 - p, 3) : Fixtures.Pop(p);
        if (body == Globe.Sol) return new(CentreX, CentreY, 0, 53 * arrival);

        float radius = body switch
        {
            _ when !Group => TerraRadius * 1.26f,
            Globe.Luna => TerraRadius * (moon ? .25f : .46f) / .85f,
            Globe.Astra => AstraRadius,
            _ => TerraRadius
        };
        float orbit = body == Globe.Astra && Group ? Outer : Inner;
        float phase = body == Globe.Astra && Group ? PI : body == Globe.Luna && !moon && Group ? 1.6f : 0;
        float u = Math.Clamp(seconds / 4.6f, 0, 1);
        float angle = 5.9f * u * u * (3 - 2 * u) + seconds * .09f + phase;
        float x = orbit * Cos(angle), y = -orbit * Sin(angle);
        float depth = y / Inner;
        if (moon)
        {
            float local = 3.7f * seconds;
            float distance = Satellite * Perspective(depth);
            x += distance * Cos(local);
            y -= distance * Sin(local);
            depth -= Satellite / Inner * Sin(local);
        }
        y *= Flatten;
        return new(CentreX + Cos(Tilt) * x - Sin(Tilt) * y, CentreY + Sin(Tilt) * x + Cos(Tilt) * y,
            depth, radius * arrival * Perspective(depth));
    }
}
