using System.ComponentModel;
using System.Runtime.InteropServices;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Windows.Interop;

namespace BorderlessFlatWindow.Windows;

public sealed class DesktopSessionNotifications : IDisposable
{
    private static readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private nint window;
    private nint powerRegistration;
    public bool IsRegistered => window != 0 && powerRegistration != 0;
    public DesktopSessionNotifications(nint window)
    {
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (window == 0 || thread != NativeMethods.GetCurrentThreadId() || process != (uint)Environment.ProcessId)
            throw new ArgumentException("Session notifications require this thread's own window.", nameof(window));
        if (!WTSRegisterSessionNotification(window, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError(), "Session notifications are unavailable.");
        powerRegistration = RegisterSuspendResumeNotification(window, 0); // DEVICE_NOTIFY_WINDOW_HANDLE
        if (powerRegistration == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            WTSUnRegisterSessionNotification(window);
            throw new Win32Exception(error, "Suspend/resume notifications are unavailable.");
        }
        this.window = window;
    }
    public void Dispose()
    {
        if (window == 0) return;
        UnregisterSuspendResumeNotification(powerRegistration); powerRegistration = 0;
        WTSUnRegisterSessionNotification(window); window = 0;
    }
    public static bool TryRead(int message, nuint parameter, out DesktopLifecycleSignal signal)
    {
        DesktopLifecycleSignal? value = message switch
        {
            0x007E => DesktopLifecycleSignal.DisplayChanged,
            0x02E0 => DesktopLifecycleSignal.DpiChanged,
            _ when taskbarCreated != 0 && message == taskbarCreated => DesktopLifecycleSignal.TaskbarRecreated,
            0x0218 => parameter switch { 4 => DesktopLifecycleSignal.PowerSuspending, 6 or 7 or 0x12 => DesktopLifecycleSignal.PowerResumed, _ => null },
            0x02B1 => parameter switch
            {
                2 or 4 or 6 => DesktopLifecycleSignal.SessionDisconnected,
                1 or 3 or 5 or 15 => DesktopLifecycleSignal.SessionConnected,
                7 => DesktopLifecycleSignal.SessionLocked,
                8 => DesktopLifecycleSignal.SessionUnlocked,
                _ => null
            },
            _ => null
        };
        signal = value.GetValueOrDefault(); return value.HasValue;
    }
    [DllImport("wtsapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("wtsapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(nint window);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint RegisterSuspendResumeNotification(nint recipient, uint flags);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterSuspendResumeNotification(nint registration);
}
