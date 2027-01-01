using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PresenceStudio.Core;
using Windows.Storage.Pickers;

namespace PresenceStudio;

public sealed partial class MainPage
{
    public sealed record ProfileCaption(string Name)
    {
        private readonly int split = SplitCaption(Name);

        private static int SplitCaption(string name)
        {
            var starts = System.Globalization.StringInfo.ParseCombiningCharacters(name);
            if (starts.Length <= 16) return name.Length;
            // TextBlock drops trailing spaces. Keep word separators inside one
            // block and preserve the final characters when the name is clipped.
            for (int tail = 5; tail <= 9; tail++)
            {
                var index = starts[^tail];
                if (!char.IsWhiteSpace(name[index - 1]) && !char.IsWhiteSpace(name[index])) return index;
            }
            return name.Length;
        }

        public string Head => Name[..split];
        public string Tail => Name[split..];
        public override string ToString() => Name;
    }

    private void SwitchProfile(object sender, SelectionChangedEventArgs e)
    {
        if (loading || Profiles.SelectedIndex < 0 || Profiles.SelectedIndex == Data.Selected) return;
        Data.Selected = Profiles.SelectedIndex;
        ChangedProfile();
    }

    private void ChangedProfile()
    {
        Notice.IsOpen = false;
        LoadProfile();
        Scroller.ChangeView(null, 0, null, true);
        ScheduleSave();
    }

    private async Task<string?> AskNameAsync(string title, string name)
    {
        var input = new TextBox { Header = "Profile name", MaxLength = 48, Text = name, PlaceholderText = "Weekend" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = (ElementTheme)Data.Theme, Title = title, Content = input, DefaultButton = ContentDialogButton.Primary,
            PrimaryButtonText = "Save", CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false
        };
        input.TextChanged += (_, _) =>
        {
            string proposed = input.Text.Trim();
            dialog.IsPrimaryButtonEnabled = proposed.Length > 0 &&
                !Data.Profiles.Any(p => string.Equals(p.Profile, proposed, StringComparison.OrdinalIgnoreCase));
            input.Header = proposed.Length > 0 && !dialog.IsPrimaryButtonEnabled ? "Choose a different name" : "Profile name";
        };
        dialog.Opened += (_, _) => { input.Focus(FocusState.Programmatic); input.SelectAll(); };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    private async void NewProfile(object sender, RoutedEventArgs e)
    {
        if (await AskNameAsync("New profile", "") is { } name)
            Add(new Presence { Profile = name, ApplicationId = Data.Current.ApplicationId });
    }

    private async void RenameProfile(object sender, RoutedEventArgs e)
    {
        var profile = Data.Current;
        if (await AskNameAsync("Rename profile", profile.Profile) is not { } name) return;
        Data.Current = profile with { Profile = name };
        ChangedProfile();
    }

    private void DuplicateProfile(object sender, RoutedEventArgs e) => Add(Data.Current);

    private void Add(Presence draft)
    {
        try { Data.Add(draft); ChangedProfile(); }
        catch (ArgumentException error) { Warn(error.Message); }
    }

    private async void DeleteProfile(object sender, RoutedEventArgs e)
    {
        if (!Data.CanRemove(session))
        {
            Warn("Clear this presence before deleting its profile.");
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = (ElementTheme)Data.Theme, Title = $"Delete “{Data.Current.Profile}”?",
            Content = "This removes the saved profile from this PC.", PrimaryButtonText = "Delete", CloseButtonText = "Cancel"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Data.Remove();
        ChangedProfile();
    }

    private async void ExportProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "Presence Studio profile" };
            picker.FileTypeChoices.Add("Presence Studio profile", new List<string> { ".json" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));
            if (await picker.PickSaveFileAsync() is { } file) LibraryStore.Export(file.Path, Data.Current);
        }
        catch (Exception ex) { Warn($"Couldn’t export the profile. Choose a writable JSON file. {ex.Message}"); }
    }

    private async void ImportProfile(object sender, RoutedEventArgs e)
    {
        Presence imported;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            imported = LibraryStore.Import(file.Path);
        }
        catch (Exception)
        {
            Warn("Couldn’t import the file. Choose a JSON profile exported from Presence Studio.");
            return;
        }
        try { Data.Add(imported, imported: true); }
        catch (ArgumentException error) { Warn(error.Message); return; }
        ChangedProfile();
        if (ReviewImages.Visibility != Visibility.Visible) return;
        try { await AskAboutArtworkAsync(); }
        catch (Exception) { Warn("Profile imported. Choose Review image links to enable previews."); }
    }
}
