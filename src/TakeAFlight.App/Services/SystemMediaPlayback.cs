using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using MediaSession = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using MediaManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace TakeAFlight.App.Services;

#pragma warning disable CA1416 // The Windows media session is acquired only after the version check in SetActive.
internal sealed class SystemMediaPlayback(Dispatcher dispatcher)
{
    private MediaManager? manager;
    private MediaSession? session;
    private GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline;
    private bool active;
    private bool requestingManager;
    private bool loadingTrack;
    private int trackRequest;
    private double playbackRate;
    private double positionAtUpdate;
    private long updatedAt;

    public event Action? Changed;
    public string Title { get; private set; } = string.Empty;
    public string Artist { get; private set; } = string.Empty;
    public BitmapSource? Artwork { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool CanToggle { get; private set; }
    public bool CanPrevious { get; private set; }
    public bool CanNext { get; private set; }

    public void SetActive(bool value)
    {
        if (active == value || (value && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)))
            return;
        active = value;
        if (value)
        {
            if (manager is not null)
                AttachManager();
            else if (!requestingManager)
                _ = RequestManagerAsync();
        }
        else
        {
            if (manager is not null)
            {
                manager.CurrentSessionChanged -= CurrentSessionChanged;
                manager.SessionsChanged -= SessionsChanged;
            }
            SetSession(null);
        }
    }

    private async Task RequestManagerAsync()
    {
        requestingManager = true;
        try
        {
            manager = await MediaManager.RequestAsync();
            if (active && manager is not null)
                AttachManager();
        }
        catch (Exception exception) when (MediaUnavailable(exception)) { }
        finally { requestingManager = false; }
    }

    private void AttachManager()
    {
        if (manager is null)
            return;
        manager.CurrentSessionChanged += CurrentSessionChanged;
        manager.SessionsChanged += SessionsChanged;
        SelectSession();
    }

    private void CurrentSessionChanged(MediaManager sender, CurrentSessionChangedEventArgs args) => Post(SelectSession);
    private void SessionsChanged(MediaManager sender, SessionsChangedEventArgs args) => Post(SelectSession);

    private void SelectSession()
    {
        if (!active || manager is null)
            return;
        try
        {
            SetSession(manager.GetCurrentSession());
        }
        catch (Exception exception) when (MediaUnavailable(exception)) { SetSession(null); }
    }

    private void SetSession(MediaSession? next)
    {
        if (Equals(session, next))
            return;
        if (session is not null)
        {
            session.MediaPropertiesChanged -= MediaChanged;
            session.PlaybackInfoChanged -= PlaybackChanged;
            session.TimelinePropertiesChanged -= TimelineChanged;
        }
        session = next;
        trackRequest++;
        loadingTrack = false;
        Title = Artist = string.Empty;
        Artwork = null;
        timeline = null;
        playbackRate = positionAtUpdate = 0;
        IsPlaying = CanToggle = CanPrevious = CanNext = false;
        if (next is null)
        {
            Changed?.Invoke();
            return;
        }
        next.MediaPropertiesChanged += MediaChanged;
        next.PlaybackInfoChanged += PlaybackChanged;
        next.TimelinePropertiesChanged += TimelineChanged;
        RefreshPlayback(next);
    }

    private void MediaChanged(MediaSession sender, MediaPropertiesChangedEventArgs args) => Post(() =>
    {
        if (Equals(sender, session)) _ = RefreshTrackAsync(sender);
    });

    private void PlaybackChanged(MediaSession sender, PlaybackInfoChangedEventArgs args) => Post(() => RefreshPlayback(sender));
    private void TimelineChanged(MediaSession sender, TimelinePropertiesChangedEventArgs args) => Post(() => RefreshPlayback(sender));

    private void RefreshPlayback(MediaSession target)
    {
        if (!Equals(session, target))
            return;
        try
        {
            var info = target.GetPlaybackInfo();
            var currentTimeline = target.GetTimelineProperties();
            var controls = info.Controls;
            var playing = info.PlaybackStatus == PlaybackStatus.Playing;
            var rate = info.PlaybackRate ?? 1;
            if (!double.IsFinite(rate)) rate = 1;
            if (timeline is null || currentTimeline.LastUpdatedTime != timeline.LastUpdatedTime ||
                currentTimeline.Position != timeline.Position || currentTimeline.StartTime != timeline.StartTime || currentTimeline.EndTime != timeline.EndTime)
            {
                positionAtUpdate = (currentTimeline.Position - currentTimeline.StartTime).TotalSeconds;
                if (playing && currentTimeline.LastUpdatedTime > DateTimeOffset.UnixEpoch)
                    positionAtUpdate += Math.Max(0, (DateTimeOffset.UtcNow - currentTimeline.LastUpdatedTime).TotalSeconds) * rate;
            }
            else
            {
                positionAtUpdate = EstimatedPosition();
            }
            timeline = currentTimeline;
            updatedAt = Environment.TickCount64;
            playbackRate = playing ? rate : 0;
            IsPlaying = playing;
            var hasTrack = info.PlaybackStatus is not (PlaybackStatus.Closed or PlaybackStatus.Stopped);
            CanToggle = hasTrack && (controls.IsPlayPauseToggleEnabled || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled));
            CanPrevious = hasTrack && controls.IsPreviousEnabled;
            CanNext = hasTrack && controls.IsNextEnabled;
            if (!hasTrack && (Title.Length != 0 || Artist.Length != 0 || Artwork is not null))
            {
                Title = Artist = string.Empty;
                Artwork = null;
            }
            Changed?.Invoke();
            if (hasTrack && Title.Length == 0 && !loadingTrack)
                _ = RefreshTrackAsync(target);
        }
        catch (Exception exception) when (MediaUnavailable(exception)) { }
    }

    private async Task RefreshTrackAsync(MediaSession target)
    {
        var request = ++trackRequest;
        loadingTrack = true;
        try
        {
            var media = await target.TryGetMediaPropertiesAsync();
            if (request != trackRequest || media is null ||
                target.GetPlaybackInfo().PlaybackStatus is PlaybackStatus.Closed or PlaybackStatus.Stopped)
                return;
            var title = media.Title?.Trim() ?? string.Empty;
            var artist = media.Artist?.Trim() ?? string.Empty;
            if (artist.Length == 0) artist = media.AlbumArtist?.Trim() ?? string.Empty;
            if (Title != title || Artist != artist)
                Artwork = null;
            Title = title;
            Artist = artist;
            Changed?.Invoke();
            var image = await LoadArtworkAsync(media.Thumbnail);
            if (request == trackRequest && target.GetPlaybackInfo().PlaybackStatus is not (PlaybackStatus.Closed or PlaybackStatus.Stopped))
            {
                Artwork = image;
                Changed?.Invoke();
            }
        }
        catch (Exception exception) when (MediaUnavailable(exception)) { }
        finally { if (request == trackRequest) loadingTrack = false; }
    }

    private static async Task<BitmapSource?> LoadArtworkAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null)
            return null;
        using var stream = await thumbnail.OpenReadAsync();
        if (stream.Size is 0 or > 8_388_608)
            return null;
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        var length = await reader.LoadAsync((uint)stream.Size);
        var bytes = new byte[length];
        reader.ReadBytes(bytes);
        using var imageStream = new MemoryStream(bytes, writable: false);
        var frame = new BitmapImage();
        frame.BeginInit();
        frame.CacheOption = BitmapCacheOption.OnLoad;
        frame.DecodePixelWidth = 180;
        frame.StreamSource = imageStream;
        frame.EndInit();
        frame.Freeze();
        return frame;
    }

    private double EstimatedPosition() => positionAtUpdate + (Environment.TickCount64 - updatedAt) / 1000.0 * playbackRate;

    public (double Position, double Duration)? GetProgress()
    {
        if (Title.Length == 0 || timeline is null || timeline.EndTime <= timeline.StartTime)
            return null;
        var duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;
        return (Math.Clamp(EstimatedPosition(), 0, duration), duration);
    }

    public Task PreviousAsync() => SendAsync(target => target.TrySkipPreviousAsync());
    public Task NextAsync() => SendAsync(target => target.TrySkipNextAsync());
    public Task ToggleAsync() => SendAsync(target => target.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled
        ? target.TryTogglePlayPauseAsync() : IsPlaying ? target.TryPauseAsync() : target.TryPlayAsync());

    private async Task SendAsync(Func<MediaSession, Windows.Foundation.IAsyncOperation<bool>> action)
    {
        if (session is not { } target)
            return;
        try
        {
            await action(target);
            RefreshPlayback(target);
        }
        catch (Exception exception) when (MediaUnavailable(exception)) { }
    }

    private void Post(Action action) => dispatcher.BeginInvoke(DispatcherPriority.Background, action);

    private static bool MediaUnavailable(Exception exception) => exception is COMException or IOException or FormatException or
        UnauthorizedAccessException or InvalidOperationException or NotSupportedException;
}
