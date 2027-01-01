using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace PresenceStudio;

public sealed partial class MainPage
{
    private bool showingSettings;

    private async void ShowSettings(object sender, RoutedEventArgs e)
    {
        if (showingSettings || quitting || !IsLoaded) return;
        showingSettings = true;
        try { await OpenSettingsAsync(ReferenceEquals(sender, UpdateIndicator)); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or OperationCanceledException)
        {
            if (!quitting) Warn("Settings couldn’t open. Finish the current dialog and try again.");
        }
        finally { showingSettings = false; }
    }

    private async Task OpenSettingsAsync(bool showUpdates)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = (ElementTheme)Data.Theme, Title = "Settings",
            CloseButtonText = "Done", SecondaryButtonText = "Quit app"
        };
        var panel = new StackPanel { Spacing = 12, MinWidth = 300 };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        panel.Children.Add(note);
        void Issue(string text)
        {
            note.Text = text;
            note.Visibility = Visibility.Visible;
        }
        var theme = new ComboBox
        {
            Header = "Appearance", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { "Use Windows setting", "Light", "Dark" }, SelectedIndex = Data.Theme
        };
        theme.SelectionChanged += (_, _) =>
        {
            Data.Theme = theme.SelectedIndex;
            Host.ApplySettings();
            dialog.RequestedTheme = (ElementTheme)Data.Theme;
            ScheduleSave();
        };
        panel.Children.Add(theme);
        panel.Children.Add(new TextBlock
        {
            Text = "Accent colors follow Windows Settings › Personalization › Colors.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8
        });
        ToggleSwitch Toggle(string name, bool value, Action<bool>? update, string? hint = null)
        {
            var row = new Grid { ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new());
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            labels.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap });
            if (hint != null) labels.Children.Add(new TextBlock
                { Text = hint, FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = .8 });
            var toggle = new ToggleSwitch { IsOn = value, MinWidth = 0, OnContent = "", OffContent = "" };
            AutomationProperties.SetName(toggle, name);
            toggle.Toggled += (_, _) =>
            {
                if (update == null) return;
                update(toggle.IsOn);
                ScheduleSave();
            };
            Grid.SetColumn(toggle, 1);
            row.Children.Add(labels);
            row.Children.Add(toggle);
            panel.Children.Add(row);
            return toggle;
        }
        Toggle("UI sounds", Data.Sounds, on => { Data.Sounds = on; Host.ApplySettings(); });
        Toggle("Web image previews", Data.WebPreviews, on =>
        {
            Data.WebPreviews = on;
            RefreshArtwork();
        }, "Contact image hosts to preview links and GIFs. Imported links need your approval.");
        var startup = Toggle("Start with Windows", false, null, "Open Presence Studio when you sign in.");
        startup.IsEnabled = false;
        dialog.Opened += (_, _) =>
        {
            try
            {
                startup.IsOn = WindowsRelease.StartsAtLogin();
                startup.IsEnabled = true;
            }
            catch { Issue("Windows startup settings couldn’t be read."); }
        };
        startup.Toggled += (_, _) =>
        {
            if (!startup.IsEnabled) return;
            startup.IsEnabled = false;
            try { WindowsRelease.SetStartup(startup.IsOn); }
            catch
            {
                startup.IsOn = !startup.IsOn;
                Issue("Windows blocked the change. Check Apps › Startup in Windows Settings.");
            }
            finally { startup.IsEnabled = true; }
        };
        Toggle("Start in tray", Data.StartInTray, on => Data.StartInTray = on,
            "Launch hidden. Click the tray icon to reopen.");
        Toggle("Minimize to tray", Data.MinimizeToTray, on => Data.MinimizeToTray = on);
        Toggle("Close to tray", Data.CloseToTray, on => Data.CloseToTray = on,
            "Keep sharing after you close the window.");
        Toggle("Resume last presence", Data.AutoApply, on =>
        {
            Data.AutoApply = on;
            Data.Remember(clearing ? null : session.Published);
            if (!on) restoring?.Cancel();
        }, "Restore the last shared activity on launch. Clear it to stop resuming.");
        Action? unsubscribe = null;
        bool manageInstall = false;
        string version = WindowsRelease.Version.ToString(3);
        if (WindowsRelease.Portable)
        {
            var install = new Button { Content = UserInstall.Installed ? "Uninstall Presence Studio" : "Install for me" };
            var installNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, FontSize = 12 };
            install.Click += (_, _) =>
            {
                if (Busy || updateTask is { IsCompleted: false } && scheduledCheck == null)
                {
                    installNote.Text = "An activity or update is in progress. Try again when it finishes.";
                    installNote.Visibility = Visibility.Visible;
                    return;
                }
                manageInstall = true;
                dialog.Hide();
            };
            panel.Children.Add(install);
            panel.Children.Add(installNote);
            Toggle(UserInstall.Installed ? "Install updates on Quit" : "Check for updates automatically", Data.AutomaticUpdates, on =>
            {
                Data.AutomaticUpdates = on;
                if (!on)
                {
                    scheduledCheck?.Cancel();
                    if (prepared != null)
                    {
                        DiscardPrepared();
                        updateStatus = "Automatic updates are off.";
                        UpdateChanged?.Invoke();
                    }
                }
                else _ = UpdateAsync(automatic: true);
            }, UserInstall.Installed
                ? "Download from GitHub automatically. Updates wait until you quit, even when you close to the tray."
                : "Check GitHub at launch and every six hours. You choose when to restart.");
            unsubscribe = AddUpdateControls(panel);
        }
        else version += " development";
        panel.Children.Add(new TextBlock
        {
            Text = $"Presence Studio {version}   ·   DiscordPresenceSharp 0.2.2\nProfiles stay on this PC. Exports include your Application ID and links.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8, Margin = new(0, 8, 0, 0)
        });
        var viewport = new ScrollViewer
        {
            Content = panel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(4, 4, 16, 4)
        };
        // Keep the title and commands in reach. Constrain the scrolling region
        // even when ContentDialog measures its content with infinite height.
        void SizeSettings(XamlRoot root, XamlRootChangedEventArgs? _) =>
            viewport.MaxHeight = Math.Max(96, root.Size.Height - 224);
        AutomationProperties.SetAutomationId(viewport, "SettingsScroll");
        if (showUpdates)
            dialog.Opened += (_, _) => viewport.ChangeView(null, viewport.ScrollableHeight, null, true);
        var root = XamlRoot;
        SizeSettings(root, null);
        root.Changed += SizeSettings;
        dialog.Content = viewport;
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        finally { root.Changed -= SizeSettings; unsubscribe?.Invoke(); }
        Save();
        if (manageInstall) await ManageInstallationAsync();
        else if (result == ContentDialogResult.Secondary) Host.Quit();
    }

    internal async Task<bool> ManageInstallationAsync(bool firstRun = false)
    {
        if (!WindowsRelease.Portable || quitting || busy || clearing) return false;
        bool remove = UserInstall.Installed;
        string updates = Data.AutomaticUpdates
            ? "GitHub updates download automatically and install when you quit."
            : "Automatic updates are off. You can turn them on in Settings.";
        string restart = Active ? " Installing restarts the app and ends your current Discord connection." : "";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = (ElementTheme)Data.Theme,
            Title = remove ? "Uninstall Presence Studio?" : firstRun ? "How would you like to run Presence Studio?" : "Install Presence Studio?",
            PrimaryButtonText = remove ? "Uninstall" : firstRun ? "Install for me" : "Install and restart",
            CloseButtonText = firstRun ? "Run standalone" : "Cancel",
            Content = remove
                ? "This will quit the app and remove the installed copy and Start menu shortcut. Your profiles, settings and original download will stay on this PC."
                : $"Install for your Windows account and open from Start. {updates}\n\n{UserInstall.Folder}\n\n" +
                  (firstRun ? "Standalone runs from this file. You can install later in Settings." + restart
                            : "The app will restart. This ends your current Discord connection.")
        };
        var result = await dialog.ShowAsync();
        if (quitting) return true;
        if (firstRun)
        {
            Data.InstallChoiceMade = true;
            ScheduleSave();
            if (!Save()) return false;
        }
        if (result != ContentDialogResult.Primary) return false;
        if (!Save()) return false;
        if (updateTask is { IsCompleted: false })
        {
            scheduledCheck?.Cancel();
            await updateTask;
            if (quitting) return true;
        }
        DiscardPrepared();
        return await Host.ChangeInstallationAsync(remove);
    }
}
