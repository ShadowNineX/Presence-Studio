using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;

namespace PresenceStudio;

public sealed partial class MainPage
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Presence Studio";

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
        void Toggle(string name, bool value, Action<bool> update, string? hint = null)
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
            bool revert = false;
            toggle.Toggled += (_, _) =>
            {
                if (revert) return;
                try
                {
                    update(toggle.IsOn);
                    ScheduleSave();
                }
                catch (Exception)
                {
                    Issue("Windows blocked the startup change. Check your sign-in permissions.");
                    revert = true;
                    toggle.IsOn = !toggle.IsOn;
                    revert = false;
                }
            };
            Grid.SetColumn(toggle, 1);
            row.Children.Add(labels);
            row.Children.Add(toggle);
            panel.Children.Add(row);
        }
        Toggle("UI sounds", Data.Sounds, on => { Data.Sounds = on; Host.ApplySettings(); });
        bool start = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            start = key?.GetValue(AppName) is string;
        }
        catch (Exception) { Issue("Windows startup settings couldn’t be read."); }
        Toggle("Start with Windows", start, on =>
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) key.SetValue(AppName, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(AppName, false);
        }, "Open Presence Studio when you sign in.");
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
        panel.Children.Add(new TextBlock
        {
            Text = "Presence Studio 1.0   ·   DiscordPresenceSharp 0.2.2\nProfiles stay on this PC. Exports include your Application ID and links.",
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
        var root = XamlRoot;
        SizeSettings(root, null);
        root.Changed += SizeSettings;
        dialog.Content = viewport;
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        finally { root.Changed -= SizeSettings; }
        Save();
        if (result == ContentDialogResult.Secondary) Host.Quit();
    }
}
