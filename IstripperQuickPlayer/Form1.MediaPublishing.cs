using IStripperQuickPlayer.BLL;
using IStripperQuickPlayer.DataModel;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Windows.Media;
using Windows.Storage.Streams;

namespace IStripperQuickPlayer;

public partial class Form1
{
    private CancellationTokenSource? mediaPublishingLifetime;
    private SystemMediaTransportControls? windowsMediaControls;

    private void ConfigureMediaPublishing()
    {
        // API-only mode has other, process-local overrides on Settings.Default.
        var settings = apiOnlyMode ? new Properties.Settings() : Properties.Settings.Default;
        var item = new ToolStripMenuItem("Share now playing with Windows")
        {
            CheckOnClick = true,
            Checked = settings.ShareNowPlayingWithWindows
        };
        (apiOnlyMode ? apiOnlyContextMenu!.Items : settingsToolStripMenuItem.DropDownItems).Add(item);
        item.CheckedChanged += (_, _) =>
        {
            settings.ShareNowPlayingWithWindows = item.Checked;
            settings.Save();
            if (item.Checked)
                StartMediaPublishing();
            else
                StopMediaPublishing();
        };
        if (item.Checked)
            StartMediaPublishing();
    }

    private void StartMediaPublishing()
    {
        mediaPublishingLifetime = new();
        _ = PublishMediaStatusAsync(mediaPublishingLifetime.Token);
    }

    private void StopMediaPublishing()
    {
        mediaPublishingLifetime?.Cancel();
        mediaPublishingLifetime?.Dispose();
        mediaPublishingLifetime = null;
        ClearWindowsMediaStatus();
    }

    private void ClearWindowsMediaStatus()
    {
        if (windowsMediaControls is not { } controls)
            return;
        try
        {
            controls.ButtonPressed -= WindowsMediaButtonPressed;
            controls.IsEnabled = false;
            controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            controls.DisplayUpdater.ClearAll();
            controls.DisplayUpdater.Update();
            windowsMediaControls = null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not clear Windows media status: {ex.Message}");
        }
    }

    private async void WindowsMediaButtonPressed(SystemMediaTransportControls sender,
        SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        var button = args.Button;
        if (button is not (SystemMediaTransportControlsButton.Play or SystemMediaTransportControlsButton.Pause))
            return;
        try
        {
            await InvokeAsync(async cancellation =>
            {
                if (sender == windowsMediaControls && mediaPublishingLifetime != null &&
                    !panicActive && RestApiPlaybackControlAvailable(false, out _))
                    await TogglePlaybackPauseAsync(button == SystemMediaTransportControlsButton.Pause);
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not process Windows media button: {ex.Message}");
        }
    }

    private sealed record PublishedStatus(PublishedPlayback? Playing, PublishedPlayer? Player);
    private sealed record PublishedPlayback(string? State, string? Model, string? Outfit, string? CardName, string? CardTag);
    private sealed record PublishedPlayer(bool Panic);

    private static RandomAccessStreamReference? CreateCardThumbnail(string? cardTag)
    {
        if (string.IsNullOrEmpty(cardTag))
            return null;
        try
        {
            var card = Datastore.findCardByTag(cardTag.Split('-')[0]);
            if (card == null)
                return null;
            using var loaded = card.image == null ? ModelsLstLoader.LoadCardImage(card) : null;
            var image = card.image ?? loaded;
            if (image == null)
                return null;

            int longestEdge = Math.Max(image.Width, image.Height);
            int side = Math.Min(512, longestEdge);
            double scale = (double)side / longestEdge;
            int width = Math.Max(1, (int)Math.Round(image.Width * scale));
            int height = Math.Max(1, (int)Math.Round(image.Height * scale));
            using var thumbnail = new Bitmap(side, side, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(thumbnail))
            {
                graphics.Clear(Color.Transparent);
                graphics.DrawImage(image, (side - width) / 2, (side - height) / 2, width, height);
            }
            // Windows reads the stream after the display update, so keep it open for the reference.
            var stream = new InMemoryRandomAccessStream();
            using (var output = stream.GetOutputStreamAt(0).AsStreamForWrite())
                thumbnail.Save(output, ImageFormat.Png);
            return RandomAccessStreamReference.CreateFromStream(stream);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not load Windows media artwork: {ex.Message}");
            return null;
        }
    }

    private async Task PublishMediaStatusAsync(CancellationToken token)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(3)
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", restApiToken);
        var endpoint = new Uri($"http://127.0.0.1:{restApiPort}/api/v1/status");
        PublishedPlayback? last = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var status = await client.GetFromJsonAsync<PublishedStatus>(endpoint, token);
                    token.ThrowIfCancellationRequested();
                    var playback = status?.Playing;
                    if (status?.Player?.Panic != false || playback?.State is not ("playing" or "paused"))
                    {
                        ClearWindowsMediaStatus();
                        last = null;
                    }
                    else if (playback != last)
                    {
                        if (windowsMediaControls == null)
                        {
                            windowsMediaControls = SystemMediaTransportControlsInterop.GetForWindow(Handle);
                            windowsMediaControls.ButtonPressed += WindowsMediaButtonPressed;
                            windowsMediaControls.IsPlayEnabled = true;
                            windowsMediaControls.IsPauseEnabled = true;
                        }
                        var updater = windowsMediaControls.DisplayUpdater;
                        updater.Type = MediaPlaybackType.Music;
                        updater.MusicProperties.Title = playback.Outfit ?? playback.CardName ?? "";
                        updater.MusicProperties.Artist = playback.Model ?? "";
                        if (last == null || playback.CardTag != last.CardTag)
                            updater.Thumbnail = CreateCardThumbnail(playback.CardTag);
                        updater.Update();
                        windowsMediaControls.PlaybackStatus = playback.State == "playing"
                            ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
                        windowsMediaControls.IsEnabled = true;
                        last = playback;
                    }
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Debug.WriteLine($"Could not publish Windows media status: {ex.Message}");
                    ClearWindowsMediaStatus();
                    last = null;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
