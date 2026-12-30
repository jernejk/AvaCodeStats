using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.DirectX.Direct3D11;

namespace AvaCodeStats.MotionLab;

internal static class PixelChecks
{
    // Sample on shared key boundaries. Only the moving layer is compared, since
    // the static WPF background and text would swamp a small signal like refresh.
    static readonly (string Id, int Key)[] Probes =
    [
        ("orbit", 64), ("orbit", 89), ("planet", 51), ("luna", 42),
        ("robot", 69), ("lineup", 77), ("reset", 48), ("boost", 33), ("refresh", 18)
    ];

    static byte[] Reference(Scene scene, float time, float scale)
    {
        var art = new DrawingGroup();
        WpfRenderer.Draw(art, scene, time);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawDrawing(art);
        int width = (int)(Scene.Width * scale), height = (int)(Scene.Height * scale);
        var target = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(visual);
        byte[] result = new byte[width * height * 4];
        target.CopyPixels(result, width * 4, 0);
        return result;
    }

    internal static (double Overlap, double Error) Compare(byte[] actual, byte[] reference)
    {
        if (actual.Length != reference.Length || actual.Length % 4 != 0)
            throw new InvalidOperationException("Unexpected pixel count.");
        long intersection = 0, union = 0, error = 0;
        bool captured = false, expected = false;
        for (int i = 0; i < actual.Length; i += 4)
        {
            byte a = actual[i + 3], b = reference[i + 3];
            if (a == 0 && b == 0) continue;
            captured |= a != 0;
            expected |= b != 0;
            intersection += Math.Min(a, b);
            union += Math.Max(a, b);
            for (int j = 0; j < 3; j++) error += Math.Abs(actual[i + j] - reference[i + j]);
        }
        if (!captured || !expected) throw new InvalidOperationException("Empty motion layer.");
        return (Math.Round(100d * intersection / union, 2), Math.Round(255d * error / (3 * union), 2));
    }

    public static async Task RunAsync(bool baseline, bool shared)
    {
        using var device = NativeFrames.Device();
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f })
            await CheckScaleAsync(device, scale, baseline, shared);
    }

    static async Task CheckScaleAsync(IDirect3DDevice device, float scale, bool baseline, bool shared)
    {
        await using var renderer = new CompositionRenderer(baseline, shared);
        using var surface = renderer.Offscreen(scale);
        async Task<byte[]> At(Scene scene, float time)
        {
            await renderer.DrawAsync(scene, seek: time).WaitAsync(TimeSpan.FromSeconds(3));
            return await NativeFrames.SnapshotAsync(device, surface);
        }

        foreach (var (id, key) in Probes)
        {
            var scene = Fixtures.Create(id);
            float time = key / 30f;
            byte[] native = await At(scene, time);
            var reference = Reference(scene, time, scale);
            (double Overlap, double Error) comparison;
            try { comparison = Compare(native, reference); }
            catch (InvalidOperationException)
            {
                Console.Error.WriteLine($"Empty or invalid image at {id} key {key}, scale {scale}. Discard this run.");
                throw;
            }
            // Vertical alpha profile through the refresh strip at the sample time.
            int[] Profile(byte[] pixels) => id != "refresh" ? [] : Enumerable.Range(-6, 12)
                .Select(offset =>
                {
                    int x = (int)(475 * scale), y = (int)(116 * scale) + offset;
                    return (int)pixels[4 * (y * (int)(Scene.Width * scale) + x) + 3];
                }).ToArray();
            int? lunaPixels = null;
            if (id == "orbit")
            {
                var control = scene with { Layers = scene.Layers.Where(l => l.Body != Globe.Luna).ToArray() };
                var other = await At(control, time);
                // A blank control would otherwise read as an enormous transit.
                if (Compare(other, reference).Overlap < 85)
                    throw new InvalidOperationException("Invalid native orbit control.");
                int changed = 0;
                for (int i = 0; i < other.Length; i += 4)
                    if (Math.Abs(native[i] - other[i]) + Math.Abs(native[i + 1] - other[i + 1]) +
                        Math.Abs(native[i + 2] - other[i + 2]) > 12) changed++;
                lunaPixels = changed;
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                id, key, scale, baseline, shared, comparison.Overlap, comparison.Error, lunaPixels,
                nativeProfile = Profile(native), wpfProfile = Profile(reference)
            }));
            // Wide lab guardrails catch clipping and shifted tracks without requiring
            // bit-identical antialiasing from two different rasterizers.
            if (!baseline && (comparison.Overlap < 90 || comparison.Error > 20))
                throw new InvalidOperationException("Native visual diverged from the reference.");
            if (id == "orbit" && (key == 64 ? lunaPixels != 0 : lunaPixels < 100 * scale * scale))
                throw new InvalidOperationException("Unexpected native occlusion.");
        }
    }
}
