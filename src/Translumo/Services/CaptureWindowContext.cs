using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Translumo.Services
{
    public static class CaptureWindowContext
    {
        public static IntPtr GetExternalForeground()
        {
            var hwnd = GetForegroundWindow();
            GetWindowThreadProcessId(hwnd, out var pid);
            return pid == Environment.ProcessId ? IntPtr.Zero : hwnd;
        }
        public static void Restore(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero && IsWindow(hwnd)) SetForegroundWindow(hwnd);
        }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    }
}
