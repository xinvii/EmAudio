using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

/// <summary>The media that Windows shows in its own card, for programs that take part in that.</summary>
sealed class WindowsMedia : IMedia
{
    /// <summary>A picture can come later than the title, or be that of the title before. So it is read again for a while.</summary>
    static readonly TimeSpan CoverSettles = TimeSpan.FromSeconds(6);
    /// <summary>More than any cover needs. What is larger isn't read.</summary>
    const uint LargestCover = 20 * 1024 * 1024;

    sealed class Cover
    {
        public string Title;
        public DateTime Since;
        public byte[] Bytes;
        public ImageSource Image;
    }

    readonly object reading = new object();
    readonly AppLooks apps = new AppLooks();
    readonly Dictionary<string, Cover> covers = new Dictionary<string, Cover>();
    /// <summary>Windows' session manager, once it was asked for. Not declared as such, so that the program also starts where Windows lacks it, as the tests do.</summary>
    object manager;

    public List<Playing> List()
    {
        lock (reading)
        {
            var list = new List<Playing>();
            string current = null;
            try { current = Manager().GetCurrentSession()?.SourceAppUserModelId; }
            catch (Exception) { manager = null; } // it is asked for anew
            foreach (var session in Sessions())
            {
                try
                {
                    if (Read(session.Key, session.Value) is Playing playing) list.Add(playing);
                }
                catch (Exception) { } // the program can end at any time
            }
            var shown = list.FirstOrDefault(playing => AppOf(playing.Id) == current);
            if (shown != null) shown.IsCurrent = true;
            foreach (string gone in covers.Keys.Where(id => list.All(playing => playing.Id != id)).ToList()) covers.Remove(gone);
            return list;
        }
    }

    public void Press(string id, MediaKey key)
    {
        GlobalSystemMediaTransportControlsSession session;
        lock (reading) Sessions().TryGetValue(id, out session);
        if (session == null) return;
        if (key == MediaKey.Next) Runtime.Wait(session.TrySkipNextAsync(), 5);
        else if (key == MediaKey.Previous) Runtime.Wait(session.TrySkipPreviousAsync(), 5);
        else if (session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
        {
            // Not every program knows both ways, and a live stream may only be stopped and started.
            if (!Runtime.Wait(session.TryPauseAsync(), 5)) Runtime.Wait(session.TryTogglePlayPauseAsync(), 5);
        }
        else if (!Runtime.Wait(session.TryPlayAsync(), 5)) Runtime.Wait(session.TryTogglePlayPauseAsync(), 5);
    }

    GlobalSystemMediaTransportControlsSessionManager Manager() =>
        (GlobalSystemMediaTransportControlsSessionManager)(manager ?? (manager = Runtime.Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync())));

    /// <summary>A program can play several things. They are told apart by their number.</summary>
    Dictionary<string, GlobalSystemMediaTransportControlsSession> Sessions()
    {
        var sessions = new Dictionary<string, GlobalSystemMediaTransportControlsSession>();
        foreach (var session in Manager().GetSessions())
        {
            string app = session.SourceAppUserModelId ?? "";
            int number = 1;
            while (sessions.ContainsKey(app + "\n" + number)) number++;
            sessions[app + "\n" + number] = session;
        }
        return sessions;
    }

    static string AppOf(string id) => id.Substring(0, id.LastIndexOf('\n'));

    Playing Read(string id, GlobalSystemMediaTransportControlsSession session)
    {
        var info = session.GetPlaybackInfo();
        var status = info.PlaybackStatus;
        if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed) return null;
        var media = Runtime.Wait(session.TryGetMediaPropertiesAsync(), 3);
        if (string.IsNullOrWhiteSpace(media.Title)) return null; // Windows shows no card for these either
        string title = media.Title.Trim(), artist = string.IsNullOrWhiteSpace(media.Artist) ? null : media.Artist.Trim();
        var (name, icon) = apps.Of(AppOf(id));
        return new Playing
        {
            Id = id, App = name, Icon = icon, Title = title, Artist = artist, Cover = CoverOf(id, title + "\n" + artist, media.Thumbnail),
            IsPlaying = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            CanToggle = info.Controls.IsPlayPauseToggleEnabled || info.Controls.IsPlayEnabled || info.Controls.IsPauseEnabled,
            CanGoBack = info.Controls.IsPreviousEnabled, CanGoOn = info.Controls.IsNextEnabled,
        };
    }

    ImageSource CoverOf(string id, string title, IRandomAccessStreamReference picture)
    {
        if (!covers.TryGetValue(id, out var cover) || cover.Title != title) covers[id] = cover = new Cover { Title = title, Since = DateTime.UtcNow, Bytes = cover?.Bytes, Image = cover?.Image };
        else if (DateTime.UtcNow - cover.Since > CoverSettles) return cover.Image;
        byte[] bytes = null;
        try { bytes = picture == null ? null : ReadAll(picture); }
        catch (Exception) { } // the card then goes without
        if (bytes == null) cover.Image = null;
        else if (cover.Bytes == null || cover.Image == null || !cover.Bytes.SequenceEqual(bytes)) cover.Image = Picture(bytes);
        cover.Bytes = bytes;
        return cover.Image;
    }

    static byte[] ReadAll(IRandomAccessStreamReference picture)
    {
        var stream = Runtime.Wait(picture.OpenReadAsync(), 3);
        try
        {
            if (stream.Size == 0 || stream.Size > LargestCover) return null;
            var reader = new DataReader(stream.GetInputStreamAt(0));
            try
            {
                var bytes = new byte[Runtime.Wait(reader.LoadAsync((uint)stream.Size), 3)];
                reader.ReadBytes(bytes);
                return bytes;
            }
            finally { reader.Dispose(); }
        }
        finally { stream.Dispose(); }
    }

    /// <summary>Makes a picture of the bytes of a file, no larger than the card needs, or null.</summary>
    internal static ImageSource Picture(byte[] bytes)
    {
        const int High = 120; // enough for 40 units at 300% scaling
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = High;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze(); // so that the window's thread can show it
            return image;
        }
        catch (Exception) { return null; }
    }
}
