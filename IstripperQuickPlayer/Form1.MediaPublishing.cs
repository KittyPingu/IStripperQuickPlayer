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

    private bool mediaSeekEnabled;
    private ModelCard? standaloneCard;
    private string standaloneTag = "";

    private PublishedStatus ReadStandaloneMediaStatus()
    {
        var desktop = Volatile.Read(ref desktopSnapshot);
        string tag = GetCardTagFromAnimationPath(desktop?.Path ?? "");
        if (tag != standaloneTag)
        {
            standaloneTag = tag;
            standaloneCard = ModelsLstLoader.LoadNowPlayingCard(tag);
        }
        string state = tag.Length == 0 ? "stopped" : desktop?.State switch
        {
            3 => "playing",
            4 => "paused",
            _ => "unavailable"
        };
        return new(new(state, standaloneCard?.modelName, standaloneCard?.outfit, tag, tag,
                desktop?.Elapsed ?? 0, desktop?.Duration ?? 0, requestedPlaybackSpeed),
            new(panicActive, desktop?.SeekReady == 1, playbackControlsAvailableForAccount && playbackBridgeLoaded));
    }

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
            SetMediaSeeking(controls, false);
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
        try
        {
            await InvokeAsync(async cancellation =>
            {
                if (sender != windowsMediaControls || mediaPublishingLifetime == null || panicActive)
                    return;
                switch (button)
                {
                    case SystemMediaTransportControlsButton.Previous:
                        if (mediaSeekEnabled)
                            await SeekRestApiPlaybackAsync(new ApiSeekRequest(0, null));
                        break;
                    case SystemMediaTransportControlsButton.Next:
                        await ExecuteRestApiActionAsync("next-card");
                        break;
                    case SystemMediaTransportControlsButton.Rewind:
                    case SystemMediaTransportControlsButton.FastForward:
                        if (mediaSeekEnabled && RestApiPlaybackControlAvailable(true, out _))
                        {
                            int seconds = button == SystemMediaTransportControlsButton.Rewind ? -10 : 10;
                            if (customPlayer != null)
                                customPlayer.SeekBy(seconds);
                            else
                                await RunPlaybackOperationAsync(token => SeekAbsoluteAsync(
                                    (int)Math.Clamp((long)RequirePlaybackResult("IStripperGetElapsedMilliseconds") +
                                        seconds * 1000, 0, int.MaxValue), token));
                        }
                        break;
                    case SystemMediaTransportControlsButton.Play:
                    case SystemMediaTransportControlsButton.Pause:
                        if (RestApiPlaybackControlAvailable(false, out _))
                            await TogglePlaybackPauseAsync(button == SystemMediaTransportControlsButton.Pause);
                        break;
                }
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not process Windows media button: {ex.Message}");
        }
    }

    private void SetMediaSeeking(SystemMediaTransportControls controls, bool enabled)
    {
        if (enabled == mediaSeekEnabled)
            return;
        if (enabled)
            controls.PlaybackPositionChangeRequested += WindowsMediaPositionRequested;
        else
            controls.PlaybackPositionChangeRequested -= WindowsMediaPositionRequested;
        controls.IsPreviousEnabled = enabled;
        controls.IsRewindEnabled = enabled;
        controls.IsFastForwardEnabled = enabled;
        mediaSeekEnabled = enabled;
    }

    private async void WindowsMediaPositionRequested(SystemMediaTransportControls sender,
        PlaybackPositionChangeRequestedEventArgs args)
    {
        int target = (int)Math.Clamp(args.RequestedPlaybackPosition.TotalMilliseconds, 0, int.MaxValue);
        try
        {
            await InvokeAsync(async cancellation =>
            {
                if (sender == windowsMediaControls && mediaPublishingLifetime != null &&
                    !panicActive && mediaSeekEnabled)
                    await SeekRestApiPlaybackAsync(new ApiSeekRequest(target, null));
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Could not seek from Windows media controls: {ex.Message}");
        }
    }

    private sealed record PublishedStatus(PublishedPlayback? Playing, PublishedPlayer? Player);
    private sealed record PublishedPlayback(string? State, string? Model, string? Outfit, string? CardName, string? CardTag,
        int ElapsedMilliseconds, int DurationMilliseconds, double Speed);
    private sealed record PublishedPlayer(bool Panic, bool SeekReady, bool PlaybackControlsAvailable);

    private RandomAccessStreamReference? CreateCardThumbnail(string? cardTag)
    {
        if (string.IsNullOrEmpty(cardTag))
            return null;
        try
        {
            var card = nowPlayingOnly ? standaloneCard : Datastore.findCardByTag(cardTag.Split('-')[0]);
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
        using var client = nowPlayingOnly ? null : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(3)
        };
        if (client != null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", restApiToken);
        var endpoint = new Uri($"http://127.0.0.1:{restApiPort}/api/v1/status");
        PublishedPlayback? last = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var status = client == null ? ReadStandaloneMediaStatus() :
                        await client.GetFromJsonAsync<PublishedStatus>(endpoint, token);
                    token.ThrowIfCancellationRequested();
                    var playback = status?.Playing;
                    if (status?.Player?.Panic != false || playback?.State is not ("playing" or "paused"))
                    {
                        ClearWindowsMediaStatus();
                        last = null;
                    }
                    else
                    {
                        if (windowsMediaControls == null)
                        {
                            windowsMediaControls = SystemMediaTransportControlsInterop.GetForWindow(Handle);
                            windowsMediaControls.ButtonPressed += WindowsMediaButtonPressed;
                            windowsMediaControls.IsPlayEnabled = true;
                            windowsMediaControls.IsPauseEnabled = true;
                            windowsMediaControls.IsNextEnabled = true;
                        }
                        if (last == null || playback.CardTag != last.CardTag || playback.Model != last.Model ||
                            playback.Outfit != last.Outfit || playback.CardName != last.CardName)
                        {
                            var updater = windowsMediaControls.DisplayUpdater;
                            updater.Type = MediaPlaybackType.Music;
                            updater.MusicProperties.Title = playback.Outfit ?? playback.CardName ?? "";
                            updater.MusicProperties.Artist = playback.Model ?? "";
                            if (last == null || playback.CardTag != last.CardTag)
                                updater.Thumbnail = CreateCardThumbnail(playback.CardTag);
                            updater.Update();
                        }
                        int duration = Math.Max(0, playback.DurationMilliseconds);
                        bool canSeek = duration > 0 && status.Player.SeekReady &&
                            status.Player.PlaybackControlsAvailable && RestApiPlaybackControlAvailable(true, out _);
                        SetMediaSeeking(windowsMediaControls, canSeek);
                        var end = TimeSpan.FromMilliseconds(duration);
                        windowsMediaControls.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
                        {
                            StartTime = TimeSpan.Zero,
                            EndTime = end,
                            MinSeekTime = TimeSpan.Zero,
                            MaxSeekTime = canSeek ? end : TimeSpan.Zero,
                            Position = TimeSpan.FromMilliseconds(Math.Clamp(playback.ElapsedMilliseconds, 0, duration))
                        });
                        if (playback.Speed > 0 && playback.Speed != last?.Speed)
                            windowsMediaControls.PlaybackRate = playback.Speed;
                        if (playback.State != last?.State)
                            windowsMediaControls.PlaybackStatus = playback.State == "playing"
                                ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
                        if (last == null)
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
