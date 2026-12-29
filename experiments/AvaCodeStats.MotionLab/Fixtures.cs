using static System.MathF;
using static AvaCodeStats.MotionLab.Globe;
using static AvaCodeStats.MotionLab.SolarSystem;

namespace AvaCodeStats.MotionLab;

internal static class Fixtures
{
    public static readonly string[] Names = ["planet", "luna", "orbit", "robot", "lineup", "reset", "boost", "refresh", "still"];
    public const uint Mint = 0xff64efd1, Gold = 0xffffce75, Ink = 0xff121b32;
    private static readonly uint[] Colors = [Gold, 0xffff956b, 0xffee7081, 0xffb096ff];

    public static Scene Create(string name) => name switch
    {
        "planet" => Space(Terra),
        "luna" => Space(Luna),
        "orbit" => Space(Sol, Terra, Luna, Astra),
        "robot" or "lineup" => Robots(name == "lineup"),
        "reset" or "boost" => Notice(name == "boost"),
        "refresh" => new("refresh", "Weekly activity", "Refreshing sample data", 2.2f,
            [new(t => new(270 + 180 * (1 - Cos(Tau * t / 2.2f)), 116), [Box(0, 0, 180, 2, Mint, 1)])]),
        "still" => Create("orbit").Still(),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    static Mark Dot(float x, float y, float r, uint color, uint? edge = null) =>
        new(x, y, 2 * r, 2 * r, color, Ellipse: true, Edge: edge);
    static Mark Box(float x, float y, float w, float h, uint color, float radius) =>
        new(x, y, w, h, color, radius);
    static Mark Ring(float rx, float ry, uint color, float stroke) =>
        new(0, 0, rx * 2, ry * 2, color, Ellipse: true, Stroke: stroke);

    static float Unit(float x) => Math.Clamp(x, 0, 1);
    internal static float Pop(float x)
    {
        float t = Unit(x) - 1;
        return 1 + 2.5f * t * t * t + 1.5f * t * t;
    }
    static float Fade(float t) => Unit(t / .22f) * Unit((5.6f - t) / .55f);

    static IEnumerable<Layer> Sparks(int count)
    {
        for (int n = 0; n < count; n++)
        {
            int i = n;
            float x = 450 + (235 + i % 4 * 34) * Cos(2.4f * i), y = 214 + 139 * Sin(2.4f * i);
            yield return new(t =>
            {
                float p = Unit((t - .11f * i) / 2.8f);
                float scale = Sin(p * PI);
                return new(x, y, scale * scale, 180 * p);
            }, [Box(0, 0, 12, 2, Gold, 1), Box(0, 0, 2, 12, Gold, 1)]);
        }
    }

    internal static Scene Space(params Globe[] order)
    {
        var system = new SolarSystem(order);
        var layers = Sparks(system.Group ? 20 : 12).ToList();
        Layer Path(float radius, uint colour) =>
            new(t => new(CentreX, CentreY, 1, Tilt * 180 / PI, Fade(t)),
                [Ring(radius, radius * Flatten, colour, 1.5f)]);
        layers.Add(Path(Inner, 0x6654abcd));
        if (order.Contains(Astra)) layers.Add(Path(Outer, 0x5554abcd));
        Mark[] terra = [Dot(0, 0, TerraRadius, 0xff8ff4fa, 0xff3155c4), Box(-12, -13, 23, 14, Mint, 6),
            Box(-4, -6, 15, 14, Mint, 5), Box(0, 6, 18, 14, 0xff34c992, 6), Box(-2, 15, 9, 14, 0xff34c992, 4),
            Box(19, -12, 16, 9, 0xff39d992, 5), Box(25, -5, 8, 11, 0xff39d992, 4), Dot(-20, -20, 6, 0x77ffffff)];
        Mark[] moon = [Dot(0, 0, LunaRadius, 0xffeff3ff, 0xff8293bc), Dot(-5, 3, 4, 0x60526583), Dot(6, -4, 2, 0x60526583)];
        Mark[] giant = [Ring(64, 14, 0xffc8aaff, 5), Dot(0, 0, AstraRadius, 0xfff6dfff, 0xff763cdf),
            Box(0, 12, 85, 4, 0xffe9c4ff, 2)];
        var sun = new List<Mark> { Dot(0, 0, 78, 0x18ffb12a), Dot(0, 0, 53, 0xfffff4ad, 0xffff8520) };
        for (int i = 0; i < 24; i++)
        {
            float angle = i * Tau / 24, r = i % 2 == 0 ? 68 : 63;
            sun.Add(Box(r * Sin(angle), -r * Cos(angle), 4, r == 68 ? 20 : 10, Gold, 2) with { Degrees = i * 15 });
        }

        // Draw fixed layers on each side of Sol. Within each half Luna can also
        // pass behind Terra. Only one copy of a body is active at any instant.
        void Pass(Globe body, Mark[] art, float radius, bool nearSol, bool? nearTerra = null)
        {
            if (!order.Contains(body)) return;
            layers.Add(new(t =>
            {
                var point = system.At(body, t);
                bool hidden = (point.Depth >= 0) != nearSol;
                if (nearTerra.HasValue)
                    hidden |= (point.Depth >= system.At(Terra, t).Depth) != nearTerra.Value;
                return new(point.X, point.Y, point.Radius / radius, 5 * t - 21, Fade(t), hidden);
            }, art) { Body = body });
        }

        foreach (bool front in new[] { false, true })
        {
            if (front)
            {
                bool hasSun = order.Contains(Sol);
                layers.Add(new(t => new(CentreX, CentreY, hasSun ? system.At(Sol, t).Radius / 53 : Pop(t / .65f),
                    20 * t, Fade(t)), hasSun ? [.. sun] : [Ring(27, 27, Mint, 4), Ring(14, 14, 0xffe5fcff, 3)]));
            }
            Pass(Astra, giant, AstraRadius, front);
            if (system.Paired) Pass(Luna, moon, LunaRadius, front, false);
            Pass(Terra, terra, TerraRadius, front);
            Pass(Luna, moon, LunaRadius, front, system.Paired ? true : null);
        }
        if (!system.Group)
            return new(order[0] == Luna ? "luna" : "planet", $"{order[0]} has arrived", "A new model is available", 5.6f, [.. layers]);
        return new("orbit", order.Length == 4 ? "Four models, one launch" : "A shared launch",
            string.Join("    /    ", order), 5.6f, [.. layers]);
    }

    static Scene Robots(bool group)
    {
        var layers = Sparks(group ? 16 : 9).ToList();
        for (int j = 0; j < (group ? 4 : 1); j++)
        {
            int i = group ? j : 1;
            uint c = Colors[i];
            float start = .12f + j * .24f, x = group ? 450 + (j - 1.5f) * 172 : 450;
            float scale = group ? new[] { .78f, .95f, 1.13f, .95f }[i] : 1.55f;
            Mark[] crest = i switch
            {
                2 => [Box(0, -58, 43, 7, Gold, 3), Box(-17, -66, 7, 16, Gold, 3),
                    Box(0, -69, 7, 23, Gold, 3), Box(17, -66, 7, 16, Gold, 3)],
                3 => [Box(-33, -55, 29, 10, Gold, 5) with { Degrees = 30 },
                    Box(33, -55, 29, 10, Gold, 5) with { Degrees = -30 }],
                _ => [Box(0, -57, 5, 22, c, 2), Dot(0, -68, 6, Gold)]
            };
            Mark[] body = [Box(0, 34, 62, 49, c, 10), Box(0, 34, 25, 8, Ink, 4), Dot(-6, 34, 2.5f, Mint),
                Box(-18, 64, 18, 20, c, 4), Box(18, 64, 18, 20, c, 4),
                .. crest, Box(0, -20, 102, 61, c, 17), Box(0, -20, 88, 47, Ink, 12),
                Box(-14, -38, 42, 3, 0x444fbdff, 1)];
            var eyes = new Layer(t => new(0, -20, Alpha: Unit(1 - Sin(PI * Unit((t - start - 1.52f) / .2f)))),
                [Box(-17, 0, 10, 19, 0xfffff4cc, 5), Box(17, 0, 10, 19, 0xfffff4cc, 5)]);
            Layer Arm(int side) => new(t =>
            {
                float d = Max(0, t - start);
                float wave = (side > 0 || i == 2) ? (104 + 24 * Sin(10 * d)) * Sin(PI * Unit(d / 3.8f)) : 0;
                return new(side * 40, 18, 1, -side * (16 + wave));
            }, [Box(0, 13, 16, 39, c, 8)]);
            layers.Add(new(t =>
            {
                float d = Max(0, t - start);
                float y = 288 - 60 * scale - 48 * Sin(PI * Unit(d / .8f)) - (i == 3 ? 23 + 8 * Sin(4 * d) : 4 * Sin(5 * d));
                return new(x, y, scale * Pop(d / .54f), 3 * Sin(4 * d), Fade(t));
            }, body, Arm(-1), Arm(1), eyes));
        }
        return new(group ? "lineup" : "robot", group ? "Meet the whole crew" : "A new teammate",
            group ? "Haiku    /    Sonnet    /    Opus    /    Fable" : "Sonnet is ready to try", 5.6f, [.. layers]);
    }

    static Scene Notice(bool boost)
    {
        var layers = new List<Layer>();
        for (int j = 0; j < 24; j++)
        {
            float a = j * Tau / 24, start = .26f + j * .027f;
            layers.Add(new(t => new(315 + 21 * Sin(a), 244 - 21 * Cos(a), 1, 0, Unit((t - start) / .08f)),
                [Dot(0, 0, 2.1f, boost ? Gold : Mint)]));
        }
        if (boost)
        {
            layers.Add(new(t =>
            {
                float p = Unit((t - .75f) / .7f);
                return new(315, 244, 1 + .55f * p, 0, Unit(Sin(PI * p)) * .8f);
            }, [Ring(22, 22, Gold, 2)]));
        }
        else
        {
            for (int j = 0; j < 20; j++)
            {
                int i = j;
                layers.Add(new(t =>
                {
                    float d = Max(0, t - 1);
                    return new(315 + d * Sin(2.4f * i) * (42 + 6 * i), 285 + d * (28 - 8 * (i % 5)) + 120 * d * d,
                        1, i * 27 + 290 * d, Unit(d / .08f) * Unit((1.1f - d) / .36f));
                }, [Box(0, 0, 7, 4, Colors[i % 4], 1)]));
            }
        }
        return new(boost ? "boost" : "reset", boost ? "Double usage" : "Five hours back",
            boost ? "Temporary boost ends Friday" : "Your short limit has reset", 3.4f, [.. layers]);
    }
}
