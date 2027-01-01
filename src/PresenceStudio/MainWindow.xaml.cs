using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace PresenceStudio;

public sealed partial class MainWindow : Window
{
    private readonly Tray tray;
    private bool exiting, closed, started, showingSetup;
    internal bool HasActivity => Editor.Active;

    public MainWindow()
    {
        InitializeComponent();
        Editor.Host = this;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        int w = Math.Min((int)(1110 * dpi), area.Width - 24);
        int h = Math.Min((int)(790 * dpi), area.Height - 24);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(430 * dpi);
            presenter.PreferredMinimumHeight = (int)(420 * dpi);
        }
        Shell.ActualThemeChanged += (_, _) => UpdateCaption();
        ApplySettings();
        UpdateCaption();
        tray = new Tray(this);
        if (PortableUpdateWorker.Probing) return;
        AppWindow.Closing += (_, e) =>
        {
            if (closed) return;
            e.Cancel = true;
            if (exiting) return;
            if (Editor.Data.CloseToTray && tray.Available && Editor.Save()) AppWindow.Hide();
            else Quit();
        };
    }

    private void UpdateCaption()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var text = Shell.ActualTheme == ElementTheme.Light ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White;
        AppWindow.TitleBar.ButtonForegroundColor = text;
        AppWindow.TitleBar.ButtonInactiveForegroundColor = text;
    }

    internal void ApplySettings()
    {
        Shell.RequestedTheme = (ElementTheme)Editor.Data.Theme;
        ElementSoundPlayer.State = Editor.Data.Sounds && !App.Quiet
            ? ElementSoundPlayerState.On : ElementSoundPlayerState.Off;
    }

    internal async void Start()
    {
        if (UserInstall.Installed && !UserInstall.RemovalRequested)
        {
            try { UserInstall.Register(); }
            catch { Editor.Warn("Windows couldn’t refresh the Installed apps entry."); }
        }
        if (UserInstall.RemovalRequested)
        {
            Activate();
            if (!await ShowSetupAsync(firstRun: false)) Quit();
            return;
        }
        if (!tray.Available) TrayLost();
        else if (PortableUpdateWorker.Recovered)
        {
            Activate();
            Editor.Warn("The update couldn’t start. Your previous version was restored.");
        }
        else if (UserInstall.Handoff || !Editor.Data.LaunchHidden(tray.Available, Editor.NeedsAttention)) Activate();
        started = true;
        if (await OfferSetupAsync()) return;
        if (Editor.Data.AutoApply && Editor.Data.Resume is { } last && !Editor.NeedsAttention) await Editor.ApplyAsync(last);
    }

    private async Task<bool> OfferSetupAsync()
    {
        if (!started || showingSetup || exiting || !WindowsRelease.Portable || UserInstall.Installed ||
            Editor.Data.InstallChoiceMade || !AppWindow.IsVisible || Editor.NeedsAttention) return false;
        showingSetup = true;
        try
        {
            while (Editor.Busy && !exiting && AppWindow.IsVisible) await Task.Delay(200);
            return !exiting && AppWindow.IsVisible && await ShowSetupAsync(firstRun: true);
        }
        finally { showingSetup = false; }
    }

    private async Task<bool> ShowSetupAsync(bool firstRun)
    {
        // A ContentDialog needs the editor's XamlRoot to be connected, which
        // can happen after Activate returns on a cold launch.
        if (!Editor.IsLoaded)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Loaded(object sender, RoutedEventArgs args) => ready.TrySetResult();
            Editor.Loaded += Loaded;
            await ready.Task;
            Editor.Loaded -= Loaded;
        }
        if (exiting) return true;
        try { return await Editor.ManageInstallationAsync(firstRun); }
        catch (Exception ex)
        {
            Editor.Warn("Couldn’t open setup. Try again in Settings. " + ex.Message);
            return false;
        }
    }

    internal void Minimized()
    {
        if (!exiting && tray.Available && Editor.Data.MinimizeToTray &&
            AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
            AppWindow.Hide();
    }

    internal void TrayLost()
    {
        Restore();
        Editor.Warn("Windows couldn’t show the tray icon. Closing the window will exit Presence Studio.");
    }

    internal void Restore()
    {
        if (exiting) return;
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
        Tray.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        _ = OfferSetupAsync();
    }

    internal async void ClearFromTray() => await Editor.StopAsync();

    internal async Task<bool> ChangeInstallationAsync(bool remove)
    {
        if (exiting) return true;
        exiting = true;
        Shell.IsHitTestVisible = false;
        try
        {
            if (remove) await UserInstall.RemoveAsync();
            else await UserInstall.InstallAsync();
        }
        catch (Exception ex)
        {
            exiting = false;
            Shell.IsHitTestVisible = true;
            Editor.Warn((remove ? "Couldn’t uninstall. " : "Couldn’t install. ") + ex.Message);
            return false;
        }
        await FinishExitAsync();
        return true;
    }

    internal async Task RestartForUpdateAsync(string directory, string digest, CancellationToken token)
    {
        if (exiting || !Editor.Save()) throw new IOException("Cannot restart before saving.");
        exiting = true;
        Shell.IsHitTestVisible = false;
        try { await PortableUpdateWorker.StartAsync(directory, digest, token); }
        catch
        {
            exiting = false;
            Shell.IsHitTestVisible = true;
            throw;
        }
        // Let the task that requested this restart complete before shutdown waits on it.
        DispatcherQueue.TryEnqueue(async () => await FinishExitAsync());
    }

    internal async void Quit()
    {
        if (exiting) return;
        if (!Editor.Save())
        {
            Restore();
            var dialog = new ContentDialog
            {
                XamlRoot = Shell.XamlRoot, RequestedTheme = (ElementTheme)Editor.Data.Theme, Title = "Quit without saving?",
                Content = Editor.ResumeAtRisk
                    ? "The previous activity is still saved and may be shared on the next launch. Stay and retry saving to prevent that."
                    : "Your latest edits will be lost. You can stay and export the profile first.",
                PrimaryButtonText = "Discard and quit", CloseButtonText = "Stay"
            };
            try { if (await dialog.ShowAsync() != ContentDialogResult.Primary) return; }
            catch (System.Runtime.InteropServices.COMException) { return; }
        }
        exiting = true;
        Shell.IsHitTestVisible = false;
        await FinishExitAsync();
    }

    private async Task FinishExitAsync()
    {
        await Editor.ShutdownAsync();
        tray.Dispose();
        closed = true;
        Close();
    }

    [System.Runtime.InteropServices.DllImport("user32")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
