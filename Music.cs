using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Audio;

namespace MapImporter;

/// <summary>
/// The map's music and the sounds that come from a place. As in the game's own levels every area can have its song, which
/// fades in as she enters and out as she leaves. Triggers, buttons and talks can set off others, for a boss fight say.
/// </summary>
internal static class Music
{
    private const float DeadFade = 1f; // the game has a song of its own for that
    private const float SoundFade = 0.15f;

    /// <summary>A song the map has: its own one, an area's (trigger_music) or one to be set off (music).</summary>
    private sealed class Song
    {
        public Thing Thing;
        public Part Area;
        public string Name, Path, Until;
        public AudioClip Own;
        public float Volume, Fade;
        public bool Loop;
        /// <summary>It ends when she has done talking.</summary>
        public bool Talk;

        /// <summary>None: quiet, or it can't be played.</summary>
        public bool Quiet => Path is null && Own is null;
        public bool Same(Song o) => !Quiet && Loop == o.Loop && string.Equals(Path, o.Path, StringComparison.OrdinalIgnoreCase) && Own?.Pointer == o.Own?.Pointer;
    }

    /// <summary>A song that is being played, or fading out.</summary>
    private sealed class Voice
    {
        public Song Song;
        public Track Track;
        public float Loud;
        public bool Told;
    }

    /// <summary>A sound at a place. It can have several songs, for a button to switch between, as on a radio.</summary>
    private sealed class Spot
    {
        public Thing Thing;
        public readonly List<(string Name, string Path, AudioClip Own)> Songs = new();
        public Dial Dial;
        public float Volume, Radius, Loud;
        public bool Loop;
        public Track Track;
        public string Playing; // the song of the track
        public bool Tell; // she has just switched it on, or to another song
    }

    private static readonly List<Song> Songs = new();
    private static readonly List<Spot> Spots = new();
    private static readonly List<Voice> Voices = new();
    private static MusicPlan<Song> _plan = new();
    private static Dictionary<Thing, string> _names = new();
    private static Song _now;
    private static float _fade, _look;
    private static Transform _root;
    private static AudioMixerGroup _music, _effects;
    private static string _map, _tell;
    private static Func<string, string> _files;
    private static readonly SortedSet<string> Missing = new(StringComparer.OrdinalIgnoreCase);
    private static float _tellIn;

    public static void Clear()
    {
        Songs.Clear();
        Spots.Clear();
        Voices.Clear(); // the level took them along
        Track.Clear();
        NowPlaying.Clear();
        _plan = new();
        _names = new();
        _now = null;
        _root = null;
        _music = _effects = null;
        _look = 0f;
        _tell = null;
        _files = null;
        Missing.Clear();
    }

    /// <summary>A short sound for something of the game's own, like a door: a file of the map's or a sound of the game. Null: there's none.</summary>
    public static AudioClip Clip(Level level, string wanted)
    {
        var (path, own) = Look(level, wanted);
        if (path is null) return own;
        try { return Track.Whole(path); }
        catch (Exception e)
        {
            string why = e is SongException or System.IO.IOException or UnauthorizedAccessException ? e.Message : e.ToString();
            Plugin.L.LogWarning($"{level.Entry.Name}: the sound '{wanted}' can't be played: {why}.");
            return null;
        }
    }

    private static (string, AudioClip) Look(Level level, string wanted)
    {
        if (wanted.Length == 0) return (null, null);
        _files ??= Maps.Songs(level.Entry);
        if (_files(wanted) is { } file) return (file, null);
        if (Sounds.Own(wanted) is { } own) return (null, own);
        Missing.Add(wanted);
        return (null, null);
    }

    /// <summary>Something to be heard that can be set off by its name.</summary>
    public static bool Is(Thing t) => t.Is("music") || t.Is("sound");

    public static void Build(Level level, Transform root)
    {
        _root = root;
        _map = level.Entry.Name;
        Song Make(Thing t, Part area, string volume)
        {
            string name = t.Text("song");
            var (path, own) = Look(level, name);
            var s = new Song
            {
                Thing = t, Area = area, Name = name.Length > 0 ? name : "quiet", Path = path, Own = own, Until = t.Text("until"),
                Volume = Mathf.Clamp01(t.Num(volume, 100f) / 100f), Fade = Math.Max(0f, t.Num("fade", 2f)), Loop = area is not null || t.Is("worldspawn") || t.On("loop", true),
                Talk = t.Is("music") && t.On("conversation", false)
            };
            Songs.Add(s);
            return s;
        }

        if (level.World.Text("song").Length > 0) _plan.Map = Make(level.World, null, "song_volume");
        foreach (var p in level.Parts.Where(p => p.IsMusic)) Make(p.Thing, p, "volume");
        foreach (var t in level.Things.Where(t => t.Is("music")))
        {
            Make(t, null, "volume");
            if (t.Text("targetname").Length == 0) Plugin.L.LogWarning($"{_map}: the music at {t.Where} has no name (targetname), so nothing can set it off.");
            string until = t.Text("until");
            if (until.Length > 0 && !level.Things.Exists(n => n.Is("npc") && Parts.Named(n, until))) Plugin.L.LogWarning($"{_map}: the music at {t.Where} ends with '{until}', but no NPC is called that.");
        }
        foreach (var t in level.Things.Where(t => t.Is("sound")))
        {
            var s = new Spot
            {
                Thing = t, Volume = Mathf.Clamp01(t.Num("volume", 100f) / 100f),
                Radius = Math.Max(0.5f, t.Num("radius", 512f) / (float)World.UnitsPerMetre), Loop = t.On("loop", true)
            };
            var names = t.Text("sound").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
                if (Look(level, name) is var (path, own) && (path is not null || own is not null)) s.Songs.Add((name, path, own));
            if (names.Length == 0) Plugin.L.LogWarning($"{_map}: the sound at {t.Where} has no file.");
            s.Dial = new Dial(s.Songs.Count, s.Loop, t.On("start", true));
            Spots.Add(s);
        }
        Lacks(level);
        if (Songs.Count + Spots.Count == 0) return;

        _names = Kept.Names(level.Things.Where(Is), t => ($"{t.Class} {t.Text("song")}{t.Text("sound")}", t.At.x, t.At.y, t.At.z));
        if (Saves.Kept is { } save)
        {
            foreach (var name in save.Songs)
                if (Songs.Find(s => s.Area is null && _names.TryGetValue(s.Thing, out var n) && n == name) is { } s) _plan.Call(s);
            foreach (var s in Spots)
                if (!s.Loop) s.Dial.Off(); // it was to be heard once, back then
                else if (save.Sounds.TryGetValue(_names[s.Thing], out int song)) s.Dial.Kept = song;
        }

        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioMixerGroup>()))
        {
            var g = o?.TryCast<AudioMixerGroup>();
            if (!Util.Alive(g)) continue;
            if (g.name == "Music") _music = g;
            else if (g.name == "effectsenvironment") _effects = g;
        }
        if (_music is null || _effects is null) Plugin.L.LogWarning($"The game's volume sliders weren't found (music: {_music is not null}, sounds: {_effects is not null}).");
        Plugin.L.LogInfo($"Music: {(_plan.Map is null ? "none" : $"'{_plan.Map.Name}'")} for the whole map, {Songs.Count(s => s.Area is not null)} areas, {Songs.Count(s => s.Thing.Is("music"))} to be set off; {Spots.Count} sounds."
                         + (Saves.Kept is null ? "" : $" From the save: {_plan.Called.Count} songs set off."));
    }

    /// <summary>Says which songs and sounds aren't there, those of doors too.</summary>
    private static void Lacks(Level level)
    {
        foreach (var name in Missing)
        {
            string other = Maps.Unplayable(level.Entry, name);
            Plugin.L.LogWarning(other is null
                ? $"{_map}: there is no song or sound '{name}'. It belongs into {Path.Combine(Maps.Folder, "music")} or {Path.Combine(Maps.Folder, "sounds")}, as OGG, MP3 or WAV."
                : $"{_map}: '{Path.GetFileName(other)}' can't be played. Save it as OGG or MP3, for example with Audacity.");
        }
        // On the screen a little later: the level still has something to say itself.
        if (Missing.Count > 0) (_tell, _tellIn) = (Missing.Count == 1 ? $"No sound '{Missing.First()}', see log" : $"{Missing.Count} sounds missing, see log", 4f);
    }

    /// <summary>What a save has to remember.</summary>
    public static void Keep(Kept save)
    {
        foreach (var s in _plan.Called) save.Songs.Add(_names[s.Thing]);
        foreach (var s in Spots)
            if (s.Loop) save.Sounds[_names[s.Thing]] = s.Dial.Kept;
    }

    /// <summary>
    /// A button, trigger or talk has called this name. A button also switches off again. A music without a song ends what
    /// was set off before. How many songs and sounds have the name.
    /// </summary>
    public static int SetOff(string target, bool button)
    {
        int n = 0;
        foreach (var s in Songs)
        {
            if (!s.Thing.Is("music") || !Parts.Named(s.Thing, target)) continue;
            n++;
            if (s.Thing.Text("song").Length == 0) _plan.EndAll();
            else if (button && _plan.IsOn(s)) _plan.End(s);
            else if (!Gone(s.Until)) _plan.Call(s);
        }
        foreach (var s in Spots)
        {
            if (!Parts.Named(s.Thing, target)) continue;
            n++;
            s.Dial.Call(button);
            s.Tell = s.Loop && s.Dial.On;
            if (s.Loop) Plugin.L.LogInfo($"Sound '{target}': {(s.Dial.On ? $"'{s.Songs[s.Dial.At].Name}', {s.Dial.At + 1} of {s.Songs.Count}" : "off")}.");
            else
            {
                s.Track?.Stop();
                s.Track = null;
            }
        }
        return n;
    }

    /// <summary>A conversation is over, whichever way it ended.</summary>
    public static void TalkOver()
    {
        foreach (var s in _plan.Called.Where(s => s.Talk).ToList())
        {
            Plugin.L.LogInfo($"Music: '{s.Name}' is over, and so is the conversation.");
            _plan.End(s);
        }
    }

    /// <summary>All NPCs of this name have come and are dead.</summary>
    private static bool Gone(string npcs)
    {
        if (npcs.Length == 0) return false;
        bool any = false;
        foreach (var (t, go) in Things.Placed)
        {
            if (!t.Is("npc") || !Parts.Named(t, npcs)) continue;
            any = true;
            if (!Things.Dead(go)) return false;
        }
        return any;
    }

    // ------------------------------------------------------------------ every frame

    public static void Tick(Transform player)
    {
        if (Songs.Count + Spots.Count == 0 && _tell is null) return;
        float passed = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (_tell is not null && (_tellIn -= passed) <= 0f)
        {
            Saves.Say(_tell);
            _tell = null;
        }
        if (Songs.Count > 0) TickSongs(player, passed);
        foreach (var s in Spots) TickSpot(s, player, passed);
        NowPlaying.Tick(passed);
    }

    private static void TickSongs(Transform player, float passed)
    {
        if (Util.Alive(player))
        {
            var at = player.position;
            foreach (var s in Songs)
                if (s.Area is not null) _plan.Area(s, s.Area.Area.Touches(at.x, at.y - 1f, at.y + 0.8f, at.z, 0.25f));
        }
        _look -= passed;
        if (_look <= 0f)
        {
            _look = 0.5f;
            foreach (var s in _plan.Called.Where(s => Gone(s.Until)).ToList())
            {
                Plugin.L.LogInfo($"Music: '{s.Name}' is over, '{s.Until}' is dead.");
                _plan.End(s);
            }
        }
        var hers = GameObjects.Instance.playerHealthScript;
        bool dead = Util.Alive(hers) && hers.dead;
        var want = dead ? null : _plan.Now;
        if (want is { Quiet: true }) want = null;
        if (want != _now) Change(want, dead);

        for (int i = Voices.Count - 1; i >= 0; i--)
        {
            var v = Voices[i];
            v.Track.Tick(passed);
            if (v.Track.Problem is { } why)
            {
                Plugin.L.LogWarning($"{_map}: the song '{v.Song.Name}' can't be played: {why}.");
                Saves.Say($"Can't play '{v.Song.Name}', see log");
                (v.Song.Path, v.Song.Own) = (null, null);
            }
            bool on = v.Song == _now && !v.Song.Quiet;
            if (on && v.Track.On && !v.Told)
            {
                v.Told = true;
                NowPlaying.Show(v.Track, v.Song.Own, v.Song.Name);
            }
            if (v.Track.Over)
            {
                if (on) _plan.End(v.Song);
                on = false;
            }
            else if (v.Track.On)
            {
                float to = on ? v.Song.Volume : 0f, step = _fade <= 0f ? 1f : passed / _fade * Math.Max(v.Song.Volume, 0.05f);
                v.Loud = Mathf.MoveTowards(v.Loud, to, step);
                v.Track.Volume = v.Loud;
            }
            if (on || v.Loud > 0f && !v.Track.Over && v.Track.Problem is null) continue;
            v.Track.Stop();
            Voices.RemoveAt(i);
        }
    }

    /// <summary>Another song from now on. It takes as long as the new one says; into quiet, as the old one says.</summary>
    private static void Change(Song want, bool dead)
    {
        _fade = dead ? DeadFade : (want ?? _now).Fade;
        Plugin.L.LogInfo($"Music: {(_now is null ? "quiet" : $"'{_now.Name}'")} -> {(want is null ? "quiet" : $"'{want.Name}'")} ({(dead ? "she is dead" : want is null ? "nothing here" : want.Area is not null ? "area" : want.Thing.Is("music") ? "set off" : "the map's own")}), {_fade:0.#} s.");
        _now = want;
        if (want is null) return;
        // The same song goes on, only as loud as it is here.
        if (Voices.Find(v => v.Song == want || v.Song.Same(want)) is { } have) { have.Song = want; return; }
        Voices.Add(new Voice { Song = want, Track = new Track(want.Name, want.Path, want.Own, want.Loop, _music, _root, Vector3.zero, 0f) });
    }

    private static void TickSpot(Spot s, Transform player, float passed)
    {
        if (s.Songs.Count == 0) return;
        var song = s.Songs[s.Dial.At];
        if (s.Track is null)
        {
            if (!s.Dial.On) return;
            s.Loud = s.Loop ? 0f : s.Volume;
            s.Track = new Track(song.Name, song.Path, song.Own, s.Loop, _effects, _root, s.Thing.At, s.Radius);
            s.Track.Volume = s.Loud;
            s.Playing = song.Name;
        }
        bool on = s.Dial.On && s.Playing == song.Name;
        s.Track.Tick(passed);
        if (s.Track.Problem is { } why)
        {
            Plugin.L.LogWarning($"{_map}: the sound '{s.Playing}' can't be played: {why}.");
            Saves.Say($"Can't play '{s.Playing}', see log");
            int bad = s.Songs.FindIndex(o => o.Name == s.Playing);
            s.Songs.RemoveAt(bad);
            s.Dial.Drop(bad);
        }
        else if (!s.Track.Over)
        {
            s.Loud = Mathf.MoveTowards(s.Loud, on ? s.Volume : 0f, passed / SoundFade);
            s.Track.Volume = s.Loud;
            if (s.Tell && on && s.Track.On)
            {
                s.Tell = false;
                // Only a radio is music, not a machine: it has several songs, or one with a title.
                if ((s.Songs.Count > 1 || s.Track.Titled) && Util.Alive(player) && Vector3.Distance(player.position, s.Thing.At) < s.Radius) NowPlaying.Show(s.Track, song.Own, song.Name);
            }
            if (on || s.Loud > 0f) return;
        }
        else s.Dial.Off();
        s.Track.Stop();
        s.Track = null;
    }
}
