using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace PresenceStudio;

public sealed partial class MainPage
{
    private async void ShowSettings(object sender, RoutedEventArgs e)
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
        string version = WindowsRelease.Version.ToString(3);
        if (WindowsRelease.Portable)
        {
            Toggle("Check for updates automatically", Data.AutomaticUpdates, on =>
            {
                Data.AutomaticUpdates = on;
                if (!on) scheduledCheck?.Cancel();
                else _ = UpdateAsync(automatic: true);
            }, "Check GitHub at launch and every six hours. You choose when to restart.");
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
        if (ReferenceEquals(sender, UpdateIndicator))
            dialog.Opened += (_, _) => viewport.ChangeView(null, viewport.ScrollableHeight, null, true);
        var root = XamlRoot;
        SizeSettings(root, null);
        root.Changed += SizeSettings;
        dialog.Content = viewport;
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        finally { root.Changed -= SizeSettings; unsubscribe?.Invoke(); }
        Save();
        if (result == ContentDialogResult.Secondary) Host.Quit();
    }
}
