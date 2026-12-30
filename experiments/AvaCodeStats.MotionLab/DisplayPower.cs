using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace AvaCodeStats.MotionLab;

// This message-only window requests no change to session, display or power settings.
// Count transitions even if the final value matches the initial value.
internal sealed class DisplayPower : IDisposable
{
    static readonly Guid Display = new("2B84C20E-AD23-4DDF-93DB-05FFBD7EFCA5");
    static readonly Guid Supply = new("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548");
    static readonly Guid Saver = new("E00958C0-C213-4ACE-AC77-FECCED2EEEA5");

    [DllImport("user32.dll")]
    static extern nint RegisterPowerSettingNotification(nint recipient, in Guid setting, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnregisterPowerSettingNotification(nint registration);

    readonly TaskCompletionSource received = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly HwndSource sink;
    readonly nint[] registrations;
    readonly Dictionary<Guid, int> state = [];

    public string State => Value(Display) switch { 0 => "off", 1 => "on", 2 => "dim", _ => "unknown" };
    public string Source => Value(Supply) switch { 0 => "AC", 1 => "battery", 2 => "UPS", _ => "unknown" };
    public bool? Saving => Value(Saver) switch { 0 => false, 1 => true, _ => null };
    public int Changes { get; private set; }
    public int PowerChanges { get; private set; }
    int Value(Guid setting) => state.GetValueOrDefault(setting, -1);

    public DisplayPower()
    {
        sink = new HwndSource(new HwndSourceParameters("MotionLab power")
        {
            ParentWindow = -3, // HWND_MESSAGE
            WindowStyle = 0,
            Width = 0, Height = 0
        });
        sink.AddHook(OnMessage);
        registrations = [Register(Display), Register(Supply), Register(Saver)];
        nint Register(Guid setting) => RegisterPowerSettingNotification(sink.Handle, in setting, 0);
    }

    nint OnMessage(nint hwnd, int message, nint wParam, nint data, ref bool handled)
    {
        const int powerBroadcast = 0x218, settingChanged = 0x8013;
        if (message != powerBroadcast || wParam != settingChanged || data == 0) return 0;
        // POWERBROADCAST_SETTING contains a GUID, a DWORD size and the payload.
        Guid setting = Marshal.PtrToStructure<Guid>(data);
        if ((setting != Display && setting != Supply && setting != Saver) || Marshal.ReadInt32(data, 16) != 4) return 0;
        int current = Marshal.ReadInt32(data, 20);
        if (state.TryGetValue(setting, out var previous) && current != previous)
        {
            if (setting == Display) Changes++;
            else PowerChanges++;
        }
        state[setting] = current;
        if (state.Count == 3) received.TrySetResult();
        return 0;
    }

    public async Task WaitAsync()
    {
        if (!received.Task.IsCompleted) await Task.WhenAny(received.Task, Task.Delay(1000));
    }

    // A usable display is a prerequisite for this probe, never evidence of presentation.
    public void RequireDisplay()
    {
        if (State == "on" && Changes == 0) return;
        throw new TrialUnavailableException($"Session display {State}, {Changes} transitions. Discard this visual run.");
    }

    public void Dispose()
    {
        foreach (var registration in registrations)
            if (registration != 0) UnregisterPowerSettingNotification(registration);
        sink.RemoveHook(OnMessage);
        sink.Dispose();
    }
}
