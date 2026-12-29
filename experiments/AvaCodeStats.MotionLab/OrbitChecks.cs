using static System.MathF;
using static AvaCodeStats.MotionLab.Globe;
using static AvaCodeStats.MotionLab.SolarSystem;

namespace AvaCodeStats.MotionLab;

internal static class OrbitChecks
{
    static void Check(bool ok, string message)
    {
        if (ok) return;
        Console.Error.WriteLine(message);
        throw new InvalidOperationException();
    }

    public static void Run()
    {
        Sweep([Sol, Terra, Luna, Astra]);
        Sweep([Astra, Luna, Terra, Sol]);
        Sweep([Luna, Sol, Astra, Terra]);
        Sweep([Terra, Luna]);

        var solo = new SolarSystem(Luna).At(Luna, 2.1f);
        var companion = new SolarSystem(Sol, Luna).At(Luna, 2.1f);
        Check(solo.Radius > TerraRadius && companion.Radius is > 15 and < 26, "Luna without Terra");
        CheckPixels(2.1333334f, eclipsed: true);
        CheckPixels(2.9666667f, eclipsed: false);
        Console.WriteLine("PASS Luna solo, unpaired and WPF transit/eclipse pixels");
    }

    static void Sweep(Globe[] order)
    {
        var system = new SolarSystem(order);
        var scene = Fixtures.Space(order);
        float arrival = .18f * Array.IndexOf(order, Terra);
        Check(system.At(Terra, arrival + .1f).Radius > 0 && system.At(Luna, arrival + .1f).Radius == 0 &&
              system.At(Luna, arrival + .3f).Radius > 0, "Luna must follow Terra");

        // Check the actual layer order at every shared key and between keys. Depth
        // changes use the previous key until the next step in both renderers.
        var passes = scene.Layers.Select((layer, index) => (layer, index))
            .Where(p => p.layer.Body is Terra or Luna)
            .Select(p => (p.layer.Body, p.index, Keys: scene.Keys(p.layer).ToArray())).ToArray();
        int Active(Globe body, int frame) => passes.Single(pass => pass.Body == body &&
            !pass.Keys.Last(k => k.Progress <= frame / 336f + .000001f).Value.Hidden).index;

        int near = 0, far = 0;
        for (int frame = 0; frame <= 336; frame++)
        {
            float t = frame / 60f;
            var planet = system.At(Terra, t);
            var moon = system.At(Luna, t);
            int earthLayer = Active(Terra, frame), moonLayer = Active(Luna, frame);
            Check(moon.Radius <= .32f * planet.Radius, "Oversized Luna");
            if (t <= 1.6f) continue;
            Check(moon.Radius > .27f * planet.Radius, "Undersized Luna");
            float dx = moon.X - planet.X, dy = moon.Y - planet.Y;
            float distance = Sqrt(dx * dx + dy * dy);
            float height = dy * Cos(Tilt) - dx * Sin(Tilt);
            float solarHeight = (planet.Y - CentreY) * Cos(Tilt) - (planet.X - CentreX) * Sin(Tilt);
            Check((planet.Depth > 0) == (solarHeight > 0) && (planet.Radius > TerraRadius) == (solarHeight > 0),
                "Terra perspective disagrees with its orbit");
            if (distance >= planet.Radius + moon.Radius) continue;
            Check((moon.Depth > planet.Depth) == (height > 0) && (moonLayer > earthLayer) == (height > 0),
                "Incorrect occlusion during overlap");
            if (distance + moon.Radius >= planet.Radius) continue;
            if (height > 0) near++;
            else far++;
        }
        Check(near > 0 && far > 0, "Missing complete transit or eclipse");
        Console.WriteLine($"PASS {string.Join("/", order)} 337 samples, {near} transit + {far} eclipse");
    }

    static void CheckPixels(float seconds, bool eclipsed)
    {
        var scene = Fixtures.Create("orbit");
        var board = new Board(scene);
        byte[] Draw(Scene sample)
        {
            WpfRenderer.Draw(board.Art, sample, seconds);
            return Checks.Pixels(board);
        }
        var withMoon = Draw(scene);
        var withoutMoon = Draw(scene with { Layers = scene.Layers.Where(l => l.Body != Luna).ToArray() });
        Check(withMoon.AsSpan().SequenceEqual(withoutMoon) == eclipsed, "WPF Luna visibility mismatch");
    }
}
