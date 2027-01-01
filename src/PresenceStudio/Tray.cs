using System.Runtime.InteropServices;

namespace PresenceStudio;

internal sealed class Tray : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 43;
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly SubclassProc callback;
    private readonly MainWindow host;
    private IconData data;
    private bool disposed;
    internal bool Available { get; private set; }

    internal Tray(MainWindow owner)
    {
        host = owner;
        callback = Procedure;
        data = new()
        {
            Size = (uint)Marshal.SizeOf<IconData>(),
            Window = WinRT.Interop.WindowNative.GetWindowHandle(owner),
            Id = 1, Flags = 7, Callback = CallbackMessage, Tip = "Presence Studio",
            Icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"), 1, 0, 0, 0x10 | 0x40)
        };
        if (data.Icon != 0 && SetWindowSubclass(data.Window, callback, 1, 0))
            Available = Shell_NotifyIcon(0, ref data);
    }

    private nint Procedure(nint hwnd, uint message, nuint w, nint l, nuint id, nuint context)
    {
        if (!disposed && message == taskbarCreated)
        {
            Available = Shell_NotifyIcon(0, ref data);
            if (!Available) host.DispatcherQueue.TryEnqueue(host.TrayLost);
        }
        if (!disposed && message == CallbackMessage)
        {
            if (l == 0x202 || l == 0x405) host.DispatcherQueue.TryEnqueue(host.Restore);
            if (l == 0x205 || l == 0x7B) host.DispatcherQueue.TryEnqueue(Menu);
            return 0;
        }
        if (!disposed && message == 5 && w == 1 && Available)
            host.DispatcherQueue.TryEnqueue(host.Minimized);
        return DefSubclassProc(hwnd, message, w, l);
    }

    private void Menu()
    {
        if (disposed || !GetCursorPos(out var point)) return;
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            AppendMenu(menu, 0, 1, "Open Presence Studio");
            AppendMenu(menu, host.HasActivity ? 0u : 1u, 2, "Clear presence");
            AppendMenu(menu, 0x800, 0, "");
            AppendMenu(menu, 0, 3, "Quit");
            SetForegroundWindow(data.Window);
            uint command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, data.Window, 0);
            PostMessage(data.Window, 0, 0, 0);
            if (command == 1) host.Restore();
            if (command == 2) host.ClearFromTray();
            if (command == 3) host.Quit();
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (Available) Shell_NotifyIcon(2, ref data);
        Available = false;
        RemoveWindowSubclass(data.Window, callback, 1);
        if (data.Icon != 0) DestroyIcon(data.Icon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    private delegate nint SubclassProc(nint hwnd, uint msg, nuint w, nint l, nuint id, nuint context);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint h, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool RemoveWindowSubclass(nint h, SubclassProc proc, nuint id);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint h, uint msg, nuint w, nint l);
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint op, ref IconData data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint h, string file, uint type, int x, int y, uint flags);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string label);
    [DllImport("user32")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);
    [DllImport("user32")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool PostMessage(nint hwnd, uint msg, nuint w, nint l);
}
