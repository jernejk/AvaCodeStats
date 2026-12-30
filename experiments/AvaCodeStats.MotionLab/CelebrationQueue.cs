namespace AvaCodeStats.MotionLab;

[Flags]
internal enum Presentation
{
    Normal = 0, Disabled = 1, Locked = 2, Asleep = 4, FullScreen = 8,
    ReducedMotion = 16, PowerSaver = 32, Remote = 64, HighContrast = 128
}

// Synthetic events use an integer key and explicit monotonic seconds. No subscriptions,
// timers, live account data or persistence. One caller serializes offers and completions.
internal sealed class CelebrationQueue
{
    public readonly record struct Play(long Token, string Fixture, bool Still);
    readonly record struct Notice(int Key, string Fixture, long At, long? Ends)
    {
        public int Rank => Fixture switch { "reset" => 0, "boost" => 2, _ => 1 };
        public bool Expired(long now) => Ends <= now || now - At > (Rank == 1 ? 43200 : 1800);
    }

    const Presentation Hold = Presentation.Locked | Presentation.Asleep | Presentation.FullScreen;
    const Presentation Quiet = Presentation.ReducedMotion | Presentation.PowerSaver |
        Presentation.Remote | Presentation.HighContrast;
    readonly List<Notice> pending = [];
    long sequence;
    long started;
    public int Waiting => pending.Count;
    public Play? Active { get; private set; }

    // A refresh belongs to its existing chart. It never consumes a place or replaces a notice.
    public void Offer(int key, string fixture, long now, long? ends = null)
    {
        if (fixture == "refresh") return;
        if (fixture == "still" || !Fixtures.Names.Contains(fixture))
            throw new ArgumentException("Expected a celebration.");
        pending.RemoveAll(e => e.Key == key || e.Expired(now));
        var next = new Notice(key, fixture, now, ends);
        if (next.Expired(now)) return;
        int i = pending.FindIndex(e => e.Rank > next.Rank);
        pending.Insert(i < 0 ? pending.Count : i, next);
        if (pending.Count > 3) pending.RemoveAt(3);
    }

    // Caller reconciles the returned desired state, closing a superseded window first.
    // A still never restarts as motion. An interruption drops the current play.
    public Play? Advance(long now, Presentation state)
    {
        if (state.HasFlag(Presentation.Disabled))
        {
            pending.Clear();
            return Active = null;
        }
        pending.RemoveAll(e => e.Expired(now));
        if ((state & Hold) != 0) return Active = null;
        bool still = (state & Quiet) != 0;
        if (Active is { } current && now - started < 30)
        {
            if (still && !current.Still) Active = new Play(++sequence, current.Fixture, true);
            return Active;
        }
        if (pending.Count == 0) return Active = null;
        var next = pending[0];
        pending.RemoveAt(0);
        started = now;
        return Active = new Play(++sequence, next.Fixture, still);
    }

    public void Complete(long token)
    {
        if (Active?.Token == token) Active = null;
    }
}
