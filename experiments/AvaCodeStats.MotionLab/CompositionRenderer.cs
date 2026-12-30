using System.Numerics;
using System.Runtime.InteropServices;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace AvaCodeStats.MotionLab;

// One session belongs to the window's STA. WPF continues pumping messages through shutdown.
internal sealed class CompositionRenderer(bool baseline = false, bool shared = false) : IAsyncDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct QueueOptions
    {
        public int Size, ThreadType, Apartment;
    }

    [DllImport("CoreMessaging.dll", ExactSpelling = true)]
    static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out nint target);
    }

    DispatcherQueueController? ownedQueue;
    Compositor? compositor;
    DesktopWindowTarget? target;
    ContainerVisual? root;
    CompositionScopedBatch? batch;

    // Optional build experiment. Only immutable resources are reused, never
    // across compositors. Positions, keyframes and animated properties stay local.
    readonly Dictionary<uint, CompositionColorBrush>? brushes = shared ? [] : null;
    LinearEasingFunction? easing;

    static Windows.UI.Color Color(uint v) =>
        Windows.UI.Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);

    CompositionColorBrush Solid(Compositor c, uint value)
    {
        if (brushes == null) return c.CreateColorBrush(Color(value));
        if (!brushes.TryGetValue(value, out var brush))
            brushes[value] = brush = c.CreateColorBrush(Color(value));
        return brush;
    }

    void Initialize()
    {
        if (DispatcherQueue.GetForCurrentThread() == null)
        {
            const int currentThread = 2, sta = 2;
            var options = new QueueOptions { Size = Marshal.SizeOf<QueueOptions>(), ThreadType = currentThread, Apartment = sta };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out var rawQueue));
            try { ownedQueue = DispatcherQueueController.FromAbi(rawQueue); }
            finally { Marshal.Release(rawQueue); }
        }
        compositor = new Compositor();
        root = compositor.CreateContainerVisual();
    }

    // The probe owns the complete tree. No window or desktop content is an input.
    public ContainerVisual Offscreen(float scale)
    {
        IsolatedDesktop.RequireInactive();
        Initialize();
        var surface = compositor!.CreateContainerVisual();
        surface.Size = new(Scene.Width * scale, Scene.Height * scale);
        surface.Children.InsertAtTop(root!);
        SetDpi(scale);
        return surface;
    }

    public void Attach(nint hwnd)
    {
        Initialize();
        var interop = compositor.As<ICompositorDesktopInterop>();
        interop.CreateDesktopWindowTarget(hwnd, true, out var rawTarget);
        try { target = DesktopWindowTarget.FromAbi(rawTarget); }
        finally { Marshal.Release(rawTarget); }
        target.Root = root;
    }

    public void SetDpi(double scale) => root!.Scale = new((float)scale, (float)scale, 1);
    public int LayerCount => root!.Children.Count;

    public async Task DrawAsync(Scene scene, PlaybackSignals? signals = null, float? seek = null)
    {
        batch?.Dispose();
        batch = null;
        root!.Children.RemoveAll();
        if (signals != null)
        {
            batch = compositor!.CreateScopedBatch(CompositionBatchTypes.Animation);
            batch.Completed += (_, _) => signals.AnimationCompleted();
        }
        try
        {
            foreach (var layer in scene.Layers) root.Children.InsertAtTop(Build(compositor!, layer, scene, seek));
        }
        finally { batch?.End(); }
        await compositor!.RequestCommitAsync();
    }

    ContainerVisual Build(Compositor c, Layer layer, Scene scene, float? seek)
    {
        var node = c.CreateContainerVisual();
        var ink = c.CreateShapeVisual();
        // Preserve partial coverage on fractional-pixel edges, especially the refresh strip.
        ink.BorderMode = baseline ? CompositionBorderMode.Inherit : CompositionBorderMode.Soft;
        // Shapes are clipped to their local visual. Pad for stroke and antialiasing.
        static float Extent(Mark m, float axis) => m.Degrees == 0 ? (axis + m.Stroke) / 2
            : (MathF.Sqrt(m.Width * m.Width + m.Height * m.Height) + m.Stroke) / 2;
        float rx = MathF.Ceiling(layer.Marks.Max(m => MathF.Abs(m.X) + Extent(m, m.Width))) + 1;
        float ry = MathF.Ceiling(layer.Marks.Max(m => MathF.Abs(m.Y) + Extent(m, m.Height))) + 1;
        ink.Size = new(2 * rx, 2 * ry);
        ink.Offset = new(-rx, -ry, 0);
        foreach (var m in layer.Marks)
        {
            var center = new Vector2(m.X + rx, m.Y + ry);
            var size = new Vector2(m.Width, m.Height);
            CompositionSpriteShape item;
            if (m.Ellipse)
            {
                var ellipse = c.CreateEllipseGeometry();
                ellipse.Center = center;
                ellipse.Radius = size / 2;
                item = c.CreateSpriteShape(ellipse);
            }
            else
            {
                var rectangle = c.CreateRoundedRectangleGeometry();
                rectangle.Offset = center - size / 2;
                rectangle.Size = size;
                rectangle.CornerRadius = new(m.Radius);
                item = c.CreateSpriteShape(rectangle);
            }
            item.CenterPoint = center;
            item.RotationAngleInDegrees = m.Degrees;
            if (m.Edge is uint edge)
            {
                var gradient = c.CreateRadialGradientBrush();
                gradient.EllipseCenter = new(.5f);
                gradient.EllipseRadius = new(.5f);
                gradient.GradientOriginOffset = new(-.18f, -.24f);
                gradient.ColorStops.Add(c.CreateColorGradientStop(0, Color(m.Color)));
                gradient.ColorStops.Add(c.CreateColorGradientStop(1, Color(edge)));
                item.FillBrush = gradient;
            }
            else if (m.Stroke > 0)
            {
                item.StrokeThickness = m.Stroke;
                item.StrokeBrush = Solid(c, m.Color);
            }
            else item.FillBrush = Solid(c, m.Color);
            ink.Shapes.Add(item);
        }
        node.Children.InsertAtTop(ink);
        foreach (var child in layer.Children) node.Children.InsertAtTop(Build(c, child, scene, seek));

        var keys = scene.Keys(layer).ToArray();
        var first = keys[0].Value;
        node.Offset = first.Offset;
        node.Scale = new(first.Scale, first.Scale, 1);
        node.RotationAngleInDegrees = first.Degrees;
        node.Opacity = first.Opacity;
        var linear = brushes == null ? c.CreateLinearEasingFunction() : easing ??= c.CreateLinearEasingFunction();
        void Start(string property, CompositionAnimation animation)
        {
            node.StartAnimation(property, animation);
            if (seek is not float seconds) return;
            var controller = node.TryGetAnimationController(property)
                ?? throw new InvalidOperationException("Missing native animation controller.");
            controller.Pause();
            controller.Progress = seconds / scene.Seconds;
        }
        void Scalar(string property, Func<Pose, float> get)
        {
            if (keys.All(k => get(k.Value) == get(first))) return;
            var a = c.CreateScalarKeyFrameAnimation();
            a.Duration = scene.Duration;
            var previous = first;
            StepEasingFunction? step = null;
            foreach (var (p, value) in keys)
            {
                if (property == nameof(node.Opacity) && previous.Hidden != value.Hidden)
                {
                    // Transfer the body between layers in a single step, without a cross-fade.
                    step ??= c.CreateStepEasingFunction(1);
                    step.IsFinalStepSingleFrame = true;
                    a.InsertKeyFrame(p, get(value), step);
                }
                else a.InsertKeyFrame(p, get(value), linear);
                previous = value;
            }
            Start(property, a);
        }
        void Vector(string property, Func<Pose, Vector3> get)
        {
            if (keys.All(k => get(k.Value) == get(first))) return;
            var a = c.CreateVector3KeyFrameAnimation();
            a.Duration = scene.Duration;
            foreach (var (p, value) in keys) a.InsertKeyFrame(p, get(value), linear);
            Start(property, a);
        }
        Vector(nameof(node.Offset), p => p.Offset);
        Vector(nameof(node.Scale), p => new(p.Scale, p.Scale, 1));
        Scalar(nameof(node.RotationAngleInDegrees), p => p.Degrees);
        Scalar(nameof(node.Opacity), p => p.Opacity);
        return node;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (target != null) target.Root = null;
            batch?.Dispose();
            root?.Dispose();
            target?.Dispose();
            brushes?.Clear();
            easing = null;
            compositor?.Dispose();
        }
        finally
        {
            if (ownedQueue != null) await ownedQueue.ShutdownQueueAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        }
    }
}
