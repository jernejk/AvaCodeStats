using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI.Composition;
using WinRT;

namespace AvaCodeStats.MotionLab;

// Capture the renderer’s own detached visual. This code cannot select a screen or HWND.
internal static class NativeFrames
{
    [DllImport("d3d11.dll", ExactSpelling = true)]
    static extern int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels,
        uint count, uint sdk, out nint device, out uint level, nint context);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    internal static IDirect3DDevice Device()
    {
        IsolatedDesktop.RequireInactive();
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Visual capture unavailable.");
        const uint bgra = 0x20, sdk = 7;
        const int hardware = 1;
        Guid iid = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C"); // IDXGIDevice
        nint raw = 0, dxgi = 0, direct = 0;
        try
        {
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, hardware, 0, bgra, 0, 0, sdk, out raw, out _, 0));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(raw, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out direct));
            return MarshalInterface<IDirect3DDevice>.FromAbi(direct);
        }
        finally
        {
            if (direct != 0) Marshal.Release(direct);
            if (dxgi != 0) Marshal.Release(dxgi);
            if (raw != 0) Marshal.Release(raw);
        }
    }

    static async Task<byte[]> CopyAsync(Direct3D11CaptureFrame frame)
    {
        using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied);
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        var buffer = new Windows.Storage.Streams.Buffer((uint)bytes.Length);
        bitmap.CopyToBuffer(buffer);
        using var reader = DataReader.FromBuffer(buffer);
        reader.ReadBytes(bytes);
        return bytes;
    }

    const DirectXPixelFormat Format = DirectXPixelFormat.B8G8R8A8UIntNormalized;

    public static async Task<byte[]> SnapshotAsync(IDirect3DDevice device, ContainerVisual surface)
    {
        IsolatedDesktop.RequireInactive();
        var item = GraphicsCaptureItem.CreateFromVisual(surface);
        using var pool = Direct3D11CaptureFramePool.Create(device, Format, 2, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += (_, _) => arrived.TrySetResult();
        session.StartCapture();
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(3));
        using var frame = pool.TryGetNextFrame() ?? throw new InvalidOperationException();
        if (frame.ContentSize.Width != surface.Size.X || frame.ContentSize.Height != surface.Size.Y)
            throw new InvalidOperationException("Unexpected capture size.");
        return await CopyAsync(frame);
    }

    // Measure timestamps without copying the frames to the CPU.
    public static async Task RunAsync(string fixture, bool baseline)
    {
        var elapsed = Stopwatch.StartNew();
        var scene = Fixtures.Create(fixture);
        using var device = Device();
        await using var renderer = new CompositionRenderer(baseline);
        using var surface = renderer.Offscreen(1);
        var item = GraphicsCaptureItem.CreateFromVisual(surface);
        using var pool = Direct3D11CaptureFramePool.Create(device, Format, 3, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var times = new List<double>(1024);
        var signals = new PlaybackSignals();
        double firstCallback = 0;
        Exception? failure = null;
        void Arrived(Direct3D11CaptureFramePool sender, object args)
        {
            Direct3D11CaptureFrame? frame = null;
            try
            {
                frame = sender.TryGetNextFrame();
                if (frame == null || failure != null) return;
                if (times.Count == 0) firstCallback = elapsed.Elapsed.TotalMilliseconds;
                if (times.Count >= 4096 || frame.ContentSize.Width != Scene.Width || frame.ContentSize.Height != Scene.Height)
                    throw new InvalidOperationException("Unexpected capture frame.");
                times.Add(frame.SystemRelativeTime.TotalMilliseconds);
            }
            catch (Exception e) { failure = e; }
            finally { frame?.Dispose(); }
        }

        pool.FrameArrived += Arrived;
        try
        {
            await renderer.DrawAsync(scene, signals).WaitAsync(TimeSpan.FromSeconds(3));
            session.StartCapture();
            await signals.AnimationDone.WaitAsync(scene.Duration + TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            Console.Error.WriteLine($"Timed out after {times.Count} frames, span {times.LastOrDefault() - times.FirstOrDefault():F1} ms.");
            throw;
        }
        finally
        {
            pool.FrameArrived -= Arrived;
        }
        if (failure != null) throw failure;
        if (times.Count < 2) throw new InvalidOperationException("Insufficient visual frames.");
        var gaps = times.Zip(times.Skip(1), (a, b) => Math.Round(b - a, 3)).ToArray();
        if (gaps.Any(gap => gap <= 0)) throw new InvalidOperationException("Invalid frame timestamps.");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            fixture = scene.Id, baseline, frames = times.Count, firstCallbackMs = Math.Round(firstCallback, 2),
            spanMs = Math.Round(times[^1] - times[0], 2), gapsMs = gaps
        }));
    }
}
