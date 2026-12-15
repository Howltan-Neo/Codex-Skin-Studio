using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// Stand-alone, off-screen Win32 fixture. Never activates or automates a real app.
internal static class NotificationWindow
{
    private delegate IntPtr Proc(IntPtr window, uint message, IntPtr wp, IntPtr lp);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ClassInfo
    {
        public uint Style;
        public Proc Callback;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string Menu, Name;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Hwnd;
        public uint Id;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClass(ref ClassInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int ex, string cls, string title, uint style, int x, int y,
        int width, int height, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr window, uint msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, IntPtr window, uint first, uint last, uint remove);
    [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr handles, uint timeout, uint mask, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Message message);

    private static readonly Proc Callback = Receive;
    private static bool visible;
    private static string role;
    private static int round;
    private static long start;
    private static IntPtr Receive(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp)
    {
        if (msg == 0x0018 && wp != IntPtr.Zero && !visible && round > 0) {
            visible = true;
            File.WriteAllText(role + ".restored." + round, "shown");
        }
        if (msg == 0x0018 && wp == IntPtr.Zero && visible) {
            visible = false;
            long ticks = Stopwatch.GetTimestamp() - start;
            File.WriteAllText(role + ".hidden." + round, ticks.ToString());
        }
        if (msg == 0x0010) {
            // Model a slow browser close handler and a client that remains in its tray.
            if (visible) File.WriteAllText(role + ".late." + round, "late");
            Thread.Sleep(80);
            ShowWindow(hwnd, 0);
            File.WriteAllText(role + ".closed." + round, "closed");
            return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, msg, wp, lp);
    }
    public static int Main(string[] args)
    {
        role = args[0];
        var info = new ClassInfo { Name = "Chrome_WidgetWin_1", Callback = Callback,
            Instance = Process.GetCurrentProcess().MainModule.BaseAddress };
        if (RegisterClass(ref info) == 0) return 2;
        if (role == "relayOnly") {
            var relayWait = Stopwatch.StartNew();
            while (!File.Exists("relayOnly.exit")) {
                if (File.Exists("stop") || relayWait.ElapsedMilliseconds > 5000) return 5;
                Thread.Sleep(2);
            }
            return 0;
        }
        if (role == "cold" || role == "preframe") {
            File.WriteAllText(role + ".started", "ready");
            var wait = Stopwatch.StartNew();
            while (!File.Exists(role + ".create")) {
                if (File.Exists("stop") || wait.ElapsedMilliseconds > 5000) return 5;
                Thread.Sleep(2);
            }
        }
        var window = CreateWindowEx(0, info.Name, "Skin Studio test window", 0x00cf0000,
            -31000, -31000, 240, 140, IntPtr.Zero, IntPtr.Zero, info.Instance, IntPtr.Zero);
        if (window == IntPtr.Zero) return 3;
        File.WriteAllText(role + ".handle", window.ToInt64().ToString());
        var until = DateTime.UtcNow.AddSeconds(60);
        IntPtr extra = IntPtr.Zero;
        bool checkedMinimized = false, resumed = false, reshown = false;
        while (DateTime.UtcNow < until && !File.Exists("stop")) {
            if (role == "toast" && extra == IntPtr.Zero && File.Exists("two") && !File.Exists("one")) {
                extra = CreateWindowEx(0, info.Name, "Second test window", 0x00cf0000,
                    -31000, -31000, 240, 140, IntPtr.Zero, IntPtr.Zero, info.Instance, IntPtr.Zero);
                if (extra == IntPtr.Zero) return 4;
                ShowWindow(extra, 4);
                File.WriteAllText("two.ready", "ready");
            } else if (extra != IntPtr.Zero && File.Exists("one")) {
                DestroyWindow(extra);
                extra = IntPtr.Zero;
                File.WriteAllText("one.ready", "ready");
            }
            if (role == "primary" && !checkedMinimized && File.Exists("minimize")) {
                ShowWindow(window, 7); // SW_SHOWMINNOACTIVE
                checkedMinimized = true;
                File.WriteAllText("minimized", "ready");
            }
            if (role == "primary" && !resumed && File.Exists("resume")) {
                ShowWindow(window, 4); // SW_SHOWNOACTIVATE
                resumed = true;
                File.WriteAllText("resumed", "ready");
            }
            if (visible && File.Exists(role + ".dismiss." + round)) {
                ShowWindow(window, 0);
                File.WriteAllText(role + ".dismissed." + round, "dismissed");
            }
            if (!visible && !reshown && File.Exists(role + ".again." + round)) {
                reshown = true;
                ShowWindow(window, 4);
                File.WriteAllText(role + ".again-shown." + round, "again");
            }
            if (!visible && File.Exists(role + ".show." + (round + 1))) {
                round++;
                Thread.Sleep(35);
                visible = true;
                start = Stopwatch.GetTimestamp();
                ShowWindow(window, 4);
                File.WriteAllText(role + ".shown." + round, "shown");
            }
            Message message;
            while (PeekMessageW(out message, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref message);
            MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, 5, 0x04ff, 4);
        }
        DestroyWindow(window);
        return 0;
    }
}
