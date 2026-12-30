using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static AvaCodeStats.MotionLab.Presentation;

namespace AvaCodeStats.MotionLab;

internal static class OverlayChecks
{
    static void Require(bool ok, string message)
    {
        if (ok) return;
        Console.Error.WriteLine(message);
        throw new InvalidOperationException();
    }

    public static void Run()
    {
        Queue();
        int placements = 0;
        foreach (var name in Fixtures.Names.Where(id => id is not ("refresh" or "still")))
        foreach (bool still in new[] { false, true })
        {
            var card = new OverlayCard(name, still);
            var first = Pixels(card, 0);
            var later = Pixels(card, 1.5f);
            Require(first.SequenceEqual(later) == still, $"Unexpected motion in {name}, still={still}.");
            card.Clear();
            placements += Layout(card);
        }
        Console.WriteLine($"PASS overlays, 14 transparent cards, {placements} synthetic placements, 10,000 offers");
    }

    static byte[] Pixels(OverlayCard card, float seconds)
    {
        var bounds = new Rect(card.Nominal);
        int w = (int)bounds.Width, h = (int)bounds.Height;
        var visual = new DrawingVisual();
        card.SetPose(seconds);
        using (var dc = visual.RenderOpen()) card.Draw(dc, bounds);
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        var label = card.CaptionBounds(bounds);
        int centre = (int)(label.Y + label.Height / 2) * w + (int)(label.X + label.Width / 2);
        Require(pixels[3] == 0 && pixels[centre * 4 + 3] == 255, "Expected clear corner and opaque caption.");
        return pixels;
    }

    static int Layout(OverlayCard card)
    {
        var primary = new OverlayDisplay(new(0, 0, 1920, 1080), new(0, 0, 1920, 1032), 1);
        int count = 0;
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5 })
        {
            var left = new OverlayDisplay(new(-1440, -300, 1440, 2560), new(-1380, -300, 1380, 2560), scale);
            var above = new OverlayDisplay(new(0, -1080, 1920, 1080), new(0, -1020, 1920, 1020), scale);
            var small = new OverlayDisplay(new(1920, 0, 640, 480), new(1920, 0, 640, 440), scale);
            OverlayDisplay[] screens = [primary, left, above, small];
            foreach (var target in screens)
            {
                var chosen = OverlayDisplay.Select(screens, target.Screen.TopLeft);
                Require(chosen == target, "Wrong side of a shared monitor edge.");
                var r = chosen.Place(card);
                int gap = (int)Math.Ceiling(chosen.Scale * 16);
                var inner = Rect.Inflate(chosen.Work, -gap, -gap);
                Require(!r.IsEmpty && inner.Contains(r), "Clipped or off-screen.");
                if (card.Corner)
                    Require(r.TopRight == inner.TopRight, "Notice moved off its anchor.");
                else
                    Require(Math.Abs(r.Left - inner.Left - (inner.Right - r.Right)) <= 1 &&
                        Math.Abs(r.Top - inner.Top - (inner.Bottom - r.Bottom)) <= 1, "Launch not centred.");
                if (inner.Width >= card.Nominal.Width * chosen.Scale && inner.Height >= card.Nominal.Height * chosen.Scale)
                    Require(r.Width == Math.Floor(card.Nominal.Width * chosen.Scale) &&
                        r.Height == Math.Floor(card.Nominal.Height * chosen.Scale), "Incorrect DPI conversion.");
                else
                    Require(inner.Width - r.Width <= 1 || inner.Height - r.Height <= 1, "Did not fit to work area.");
                count++;
            }
            Require(OverlayDisplay.Select([primary], left.Screen.TopLeft) == primary, "Removed monitor.");
            Require(new OverlayDisplay(primary.Screen, new(0, 0, 1, 1), scale).Place(card).IsEmpty, "No room.");
        }
        return count;
    }

    static void Queue()
    {
        var q = new CelebrationQueue();
        q.Offer(0, "refresh", 0);
        Require(q.Advance(0, Normal) == null, "Chart refresh escaped.");
        q.Offer(1, "boost", 0);
        q.Offer(2, "luna", 0);
        q.Offer(2, "orbit", 1);
        q.Offer(3, "reset", 1);
        q.Offer(3, "refresh", 1);
        Require(q.Waiting == 3 && q.Advance(1, FullScreen) == null, "Blocked burst.");
        var first = q.Advance(2, Normal)!.Value;
        Require(first.Fixture == "reset" && q.Advance(31, Normal) == first, "Single active play.");
        var second = q.Advance(32, Normal)!.Value;
        q.Complete(first.Token);
        Require(second.Fixture == "orbit" && q.Active == second, "Stale completion or duplicate.");
        foreach (var state in new[] { Locked, Asleep, FullScreen })
            Require(q.Advance(33, state) == null && q.Waiting == 1, "Blocked state.");
        Require(q.Advance(34, Normal)?.Fixture == "boost", "Lost pending offer.");
        q.Offer(4, "planet", 34);
        Require(q.Advance(35, Disabled) == null && q.Waiting == 0, "Disabled must flush.");

        q.Offer(0, "boost", 36, ends: 40);
        Require(q.Advance(40, Normal) == null, "Ended boost.");
        q.Offer(0, "reset", 40);
        q.Offer(1, "lineup", 40);
        Require(q.Advance(1841, Asleep) == null && q.Waiting == 1, "Stale short reset.");
        Require(q.Advance(43241, Normal) == null, "Stale launch.");

        long now = 44000;
        foreach (var state in new[] { ReducedMotion, PowerSaver, Remote, HighContrast })
        {
            q.Offer(1, "robot", now);
            var motion = q.Advance(now, Normal)!.Value;
            var quiet = q.Advance(now + 1, state)!.Value;
            q.Complete(motion.Token);
            Require(quiet.Still && quiet.Fixture == motion.Fixture && q.Advance(now + 2, Normal) == quiet,
                "Still fallback restarted or lost.");
            q.Complete(quiet.Token);
            now += 3;
        }

        q.Offer(1, "planet", 45000);
        q.Offer(2, "luna", 45000);
        for (int i = 0; i < 10000; i++)
        {
            q.Offer(i + 3, "boost", 45000);
            Require(q.Waiting == 3, "Unbounded burst.");
        }
        q.Offer(0, "reset", 45000);
        foreach (string expected in new[] { "reset", "planet", "luna" })
        {
            var play = q.Advance(45000, Normal)!.Value;
            Require(play.Fixture == expected, "Wrong rank or FIFO order.");
            q.Complete(play.Token);
        }
        Require(q.Waiting == 0 && q.Active == null, "Queue did not drain.");
    }
}
