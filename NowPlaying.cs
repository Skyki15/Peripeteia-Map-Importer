using Il2CppInterop.Runtime;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// The game's own display of the song that is playing ("Display soundtrack" in its options). By itself it only knows the
/// songs of the game, so the map's are told to it: as there when they begin, and none twice in a row.
/// </summary>
internal static class NowPlaying
{
    private const float FadeIn = 4f; // seconds until the level is to be seen

    private static MusicTracker _tracker;
    private static (string Title, string Artist)? _next;
    private static string _last;
    private static float _age;
    private static bool _off;

    public static void Clear()
    {
        _tracker = null;
        _next = null;
        _last = null;
        _age = 0f;
        _off = false;
    }

    /// <param name="own">One of the game's own songs: the game knows who made it.</param>
    public static void Show(Track track, AudioClip own, string name)
    {
        string title = track.Title, artist = track.Artist;
        if (Util.Alive(own) && Tracker()?.trackDatabase is { } all && Util.Alive(all) && all.TryGetTrack(own.name, out var known, out var by)) (title, artist) = (known, by);
        title = string.IsNullOrWhiteSpace(title) ? name : title;
        if (title == _last) return;
        _next = (title, artist);
        Tick(0f);
    }

    public static void Tick(float passed)
    {
        _age += passed;
        if (_next is not { } song || _age < FadeIn) return;
        _next = null;
        _last = song.Title;
        string text = string.IsNullOrWhiteSpace(song.Artist) ? song.Title : $"{song.Artist} - {song.Title}";
        var tracker = Tracker();
        if (tracker is null || !Util.Alive(tracker.message) || !tracker.isOn)
        {
            if (!_off) Plugin.L.LogInfo($"Now playing: {text} (not shown: {(tracker is null || !Util.Alive(tracker.message) ? "the game's display isn't here" : "'Display soundtrack' is off in the options")}).");
            _off = true;
            return;
        }
        _off = false;
        // The game writes the artist, and the song in the line below.
        if (string.IsNullOrWhiteSpace(song.Artist)) tracker.ShowNotification("", song.Title);
        else tracker.ShowNotification(song.Title, song.Artist);
        Plugin.L.LogInfo($"Now playing: {text} (shown: {tracker.message.gameObject.activeInHierarchy}).");
    }

    private static MusicTracker Tracker()
    {
        if (Util.Alive(_tracker)) return _tracker;
        _tracker = null;
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<MusicTracker>()))
        {
            var t = o?.TryCast<MusicTracker>();
            if (Util.Alive(t) && t.gameObject.scene.IsValid()) _tracker = t;
        }
        return _tracker;
    }
}
