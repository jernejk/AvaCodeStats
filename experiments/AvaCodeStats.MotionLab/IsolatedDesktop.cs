using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AvaCodeStats.MotionLab;

// A disposable, non-input Win32 desktop for one STA. Never switch desktops or fall back
// to the caller's desktop. No rights to activate the desktop or install hooks are requested.
internal static class IsolatedDesktop
{
    const uint ReadObjects = 1, CreateWindow = 2, CreateMenu = 4, WriteObjects = 0x80;
    const int IsInputDesktop = 6; // UOI_IO

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint attributes);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetThreadDesktop(nint handle);

    [DllImport("user32.dll")]
    static extern nint GetThreadDesktop(uint thread);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetUserObjectInformationW(nint handle, int index, out int value, uint size, out uint needed);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool CloseDesktop(nint handle);

    [ThreadStatic] static nint assigned;

    internal static void RequireInactive()
    {
        if (assigned == 0 || GetThreadDesktop(GetCurrentThreadId()) != assigned)
            throw new InvalidOperationException("The playback thread is not isolated.");
        if (!GetUserObjectInformationW(assigned, IsInputDesktop, out var input, sizeof(int), out var bytes))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (bytes != sizeof(int) || input != 0)
            throw new InvalidOperationException("The desktop is not confirmed inactive.");
    }

    // An observer on a different input queue checks that click-through is not
    // just WPF returning HTTRANSPARENT to another window on the same thread.
    public static async Task<T> ObserveAsync<T>(Func<T> read)
    {
        RequireInactive();
        nint desktop = assigned;
        var value = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var observer = new Thread(() =>
        {
            try
            {
                if (!SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error());
                assigned = desktop;
                RequireInactive();
                value.SetResult(read());
            }
            catch (Exception error) { value.SetException(error); }
        }) { IsBackground = true };
        observer.Start();
        try { return await value.Task.WaitAsync(TimeSpan.FromSeconds(2)); }
        finally
        {
            if (!observer.Join(1000)) throw new TimeoutException("Observer did not exit.");
        }
    }

    public static int Run(Func<int> run, int timeoutSeconds)
    {
        nint handle = 0;
        int result = 1;
        var worker = new Thread(() =>
        {
            try
            {
                // Attach before creating the WPF dispatcher or any windows.
                handle = CreateDesktop("MotionLab-" + Guid.NewGuid().ToString("N"), 0, 0, 0,
                    ReadObjects | WriteObjects | CreateWindow | CreateMenu, 0);
                if (handle == 0 || !SetThreadDesktop(handle))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                assigned = handle;
                RequireInactive();
                result = run();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Isolated run failed ({e.GetType().Name}, 0x{e.HResult:X8}).");
            }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        if (!worker.Join(TimeSpan.FromSeconds(timeoutSeconds)))
        {
            Console.Error.WriteLine("Isolated playback timed out.");
            return 1;
        }
        // Windows requires the thread using the desktop to have exited first.
        if (handle != 0 && !CloseDesktop(handle))
        {
            Console.Error.WriteLine($"Desktop cleanup failed ({Marshal.GetLastWin32Error()}).");
            return 1;
        }
        return result;
    }
}
