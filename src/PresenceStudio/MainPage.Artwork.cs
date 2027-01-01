using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using PresenceStudio.Core;
using Windows.Graphics.Imaging;

namespace PresenceStudio;

public sealed partial class MainPage
{
    private readonly ArtworkSlot largeArtwork, smallArtwork;

    private void RefreshArtwork(bool retry = false)
    {
        var profile = Data.Current;
        var large = WebArtwork.Source(profile.Large);
        var small = WebArtwork.Source(profile.Small);
        ReviewImages.Visibility = Visible(Data.WebPreviews && !Data.CanPreview && (large != null || small != null));
        largeArtwork.Show(Data.CanPreview ? large : null, retry);
        smallArtwork.Show(Data.CanPreview ? small : null, retry);
        PreviewResult();
    }

    private void PreviewResult() => RetryImages.Visibility = Visible(largeArtwork.Failed || smallArtwork.Failed);
    private void RetryArtwork(object sender, RoutedEventArgs e) => RefreshArtwork(retry: true);
    private async void ReviewArtwork(object sender, RoutedEventArgs e) => await AskAboutArtworkAsync();

    private async Task AskAboutArtworkAsync()
    {
        var profile = Data.Current;
        var hosts = new[] { profile.Large, profile.Small }.Select(WebArtwork.Source)
            .OfType<Uri>().Select(uri => uri.IdnHost).Distinct();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = (ElementTheme)Data.Theme,
            Title = "Load images for this profile?",
            Content = $"Previewing this profile will contact {string.Join(" and ", hosts)}. These sites can see your IP address. You can keep the profile without loading the images.",
            PrimaryButtonText = "Load images", CloseButtonText = "Keep blocked"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || quitting || Data.Current != profile) return;
        Data.BlockedPreviews.Remove(profile.ProfileId);
        ScheduleSave();
        RefreshArtwork();
    }

    private sealed class ArtworkSlot(Image image, FontIcon fallback, Action changed)
    {
        private string? current;
        private CancellationTokenSource? loading;
        public bool Failed { get; private set; }

        public void Show(Uri? uri, bool retry = false)
        {
            if (current == uri?.OriginalString && !(retry && Failed)) return;
            current = uri?.OriginalString;
            loading?.Cancel();
            loading = null;
            Failed = false;
            if (image.Source is BitmapImage { IsAnimatedBitmap: true } previous) previous.Stop();
            image.Source = null;
            fallback.Visibility = Visibility.Visible;
            if (uri != null) _ = LoadAsync(uri, loading = new CancellationTokenSource());
        }

        private async Task LoadAsync(Uri uri, CancellationTokenSource request)
        {
            try
            {
                var token = request.Token;
                await Task.Delay(450, token);
                request.CancelAfter(TimeSpan.FromSeconds(25));
                var bytes = await WebArtwork.Shared.DownloadAsync(uri, token);
                using var stream = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
                if ((long)decoder.PixelWidth * decoder.PixelHeight > 16_777_216 ||
                    decoder.FrameCount > 1500) throw new InvalidDataException("Image too large.");
                stream.Seek(0);
                var bitmap = new BitmapImage { AutoPlay = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled };
                await bitmap.SetSourceAsync(stream).AsTask(token);
                if (loading != request || token.IsCancellationRequested) return;
                image.Source = bitmap;
                fallback.Visibility = Visibility.Collapsed;
            }
            catch (Exception)
            {
                // A failed preview must never block editing or applying the presence.
                if (loading == request)
                {
                    Failed = true;
                    changed();
                }
            }
            finally
            {
                if (loading == request) loading = null;
                request.Dispose();
            }
        }
    }
}
