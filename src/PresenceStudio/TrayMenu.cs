using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Windows.System;

namespace PresenceStudio;

// A flyout on the editor would be clipped to its XAML root, which may be hidden.
internal sealed class TrayMenu : IDisposable
{
    private readonly MainWindow host;
    private readonly Window popup = new() { Title = "Presence Studio menu" };
    private readonly MenuFlyoutPresenter presenter = new() { MinWidth = 232, MinHeight = 130 };
    private readonly MenuFlyoutItem open, clear;
    private bool disposed;

    internal TrayMenu(MainWindow host)
    {
        this.host = host;
        open = Item("Open Presence Studio", "\uE8A7", host.Restore);
        clear = Item("Clear presence", "\uE894", host.ClearFromTray);
        var quit = Item("Quit", "\uE7E8", host.Quit);
        presenter.ItemsSource = new MenuFlyoutItemBase[] { open, clear, new MenuFlyoutSeparator(), quit };
        presenter.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            popup.AppWindow.Hide();
        };
        popup.Content = presenter;
        popup.SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();
        popup.AppWindow.SetPresenter(OverlappedPresenter.CreateForContextMenu());
        popup.AppWindow.IsShownInSwitchers = false;
        popup.Activated += (_, e) =>
        {
            if (!disposed && e.WindowActivationState == WindowActivationState.Deactivated) popup.AppWindow.Hide();
        };
        popup.AppWindow.Closing += (_, e) =>
        {
            if (disposed) return;
            e.Cancel = true;
            popup.AppWindow.Hide();
        };
    }

    private MenuFlyoutItem Item(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) =>
        {
            popup.AppWindow.Hide();
            host.DispatcherQueue.TryEnqueue(() => { if (!disposed) action(); });
        };
        return item;
    }

    internal void Show(int x, int y)
    {
        var area = DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Nearest).WorkArea;
        popup.AppWindow.Move(new PointInt32(area.X, area.Y));
        presenter.RequestedTheme = ((FrameworkElement)host.Content).RequestedTheme;
        clear.IsEnabled = host.HasActivity;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(popup)) / 96d;
        presenter.Measure(new Windows.Foundation.Size(area.Width / scale, area.Height / scale));
        int width = Math.Min(area.Width, (int)Math.Ceiling(presenter.DesiredSize.Width * scale));
        int height = Math.Min(area.Height, (int)Math.Ceiling(presenter.DesiredSize.Height * scale));
        int left = Math.Clamp(x - width, area.X, area.X + area.Width - width);
        int top = Math.Clamp(y - height, area.Y, area.Y + area.Height - height);
        popup.AppWindow.MoveAndResize(new RectInt32(left, top, width, height));
        popup.Activate();
        Tray.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(popup));
        open.Focus(FocusState.Programmatic);
    }

    public void Dispose()
    {
        disposed = true;
        popup.Close();
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
