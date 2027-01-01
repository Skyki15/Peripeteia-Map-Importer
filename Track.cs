using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Audio;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>A song or sound that is being played: from a file, or one of the game's own.</summary>
internal sealed class Track
{
    // Short sounds are only in the memory once, however many places they're heard at.
    private static readonly Dictionary<string, AudioClip> Short = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Long = new(StringComparer.OrdinalIgnoreCase), Coming = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (string Title, string Artist)> Tags = new(StringComparer.OrdinalIgnoreCase);

    public static void Clear()
    {
        Short.Clear();
        Long.Clear();
        Coming.Clear();
        Tags.Clear();
    }

    private readonly string _path, _name;
    private readonly bool _loop;
    private readonly GameObject _go;
    private readonly AudioSource _source;
    private AudioClip _clip;
    private SongStream _stream;
    private Il2CppStructArray<float> _bridge;
    private float _quiet, _since;
    private bool _told, _missed;

    /// <summary>It is to be heard now (before, the file is still being opened).</summary>
    public bool On { get; private set; }

    /// <summary>It isn't repeated and has come to its end.</summary>
    public bool Over { get; private set; }

    /// <summary>Why it can't be played (null: it can).</summary>
    public string Problem { get; private set; }

    /// <summary>The file has a title in it, not only a name.</summary>
    public bool Titled => _path is not null && Tags.TryGetValue(_path, out var t) && t.Title is not null;
    public string Title => _path is null ? null : Titled ? Tags[_path].Title : SongTags.FromFile(_path);
    public string Artist => _path is not null && Tags.TryGetValue(_path, out var t) ? t.Artist : null;

    /// <param name="path">The file, or null for one of the game's own.</param>
    /// <param name="radius">How far it is heard, in metres (0: everywhere, as music).</param>
    public Track(string name, string path, AudioClip own, bool loop, AudioMixerGroup group, Transform parent, Vector3 at, float radius)
    {
        (_name, _path, _loop) = (name, path, loop);
        _go = new GameObject((radius > 0f ? "Sound " : "Music ") + name);
        _go.transform.SetParent(parent, false);
        _go.transform.position = at;
        _source = _go.AddComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.volume = 0f;
        _source.dopplerLevel = 0f;
        if (Util.Alive(group)) _source.outputAudioMixerGroup = group;
        if (radius > 0f)
        {
            _source.spatialBlend = 1f;
            _source.rolloffMode = AudioRolloffMode.Linear; // silent at the radius; the engine's usual way is never quite silent
            _source.minDistance = Mathf.Min(1f, radius / 8f);
            _source.maxDistance = radius;
        }
        else
        {
            _source.spatialBlend = 0f;
            _source.priority = 0; // never dropped for other sounds
        }
        if (path is null) Start(own, loop);
    }

    public float Volume { set => _source.volume = value; }

    public void Stop()
    {
        if (_stream is not null) Coming.Remove(_path);
        _stream = null;
        if (Util.Alive(_source)) _source.Stop();
        if (Util.Alive(_go)) Object.Destroy(_go);
        Drop();
    }

    /// <summary>The room of a long song isn't needed any more. Short sounds stay for the next time, until the map is over.</summary>
    private void Drop()
    {
        if (_bridge is not null && Util.Alive(_clip))
        {
            Made.Forget(_clip);
            Object.Destroy(_clip);
        }
        _clip = null;
        _bridge = null;
    }

    private void Start(AudioClip clip, bool loop)
    {
        _clip = clip;
        _source.clip = clip;
        _source.loop = loop;
        _source.Play();
        On = true;
    }

    public void Tick(float passed)
    {
        if (Problem is not null || Over) return;
        if (_path is not null && (!On || _stream is { Whole: false })) Feed();
        if (!On) return;

        _since += passed;
        if (!_told && _since > 2f)
        {
            _told = true;
            var g = _source.outputAudioMixerGroup;
            Plugin.L.LogInfo($"'{_name}' plays: {(_source.isPlaying ? "yes" : "NO")}, at {_source.timeSamples / (float)Math.Max(1, _clip.frequency):0.0} s, volume {_source.volume:0.00}, on '{(Util.Alive(g) ? g.name : "nothing")}'.");
        }
        if (_source.isPlaying) { _quiet = 0f; return; }
        _quiet += passed;
        if (!_loop && _stream is not { Whole: false })
        {
            Over = _quiet > 0.3f;
            return;
        }
        // It should go on for ever: headphones plugged in or out make the engine start all over again, without it.
        if (_quiet < 1.5f) return;
        _quiet = 0f;
        Plugin.L.LogInfo($"'{_name}' was stopped by the engine, it starts again.");
        if (_path is null) { _source.Play(); return; }
        Short.Remove(_path);
        Drop();
        _stream = null;
        On = false;
    }

    /// <summary>Opens the file and hands the engine what has been read of it.</summary>
    private void Feed()
    {
        if (_stream is null)
        {
            if (Short.TryGetValue(_path, out var have) && Util.Alive(have)) { Start(have, _loop); return; }
            if (!Long.Contains(_path) && !Coming.Add(_path)) return; // on its way for another place
            _stream = new SongStream(_path, _loop);
        }
        if (!_stream.Opened) return;
        if (Failed()) return;
        if (_bridge is null)
        {
            Tags[_path] = (_stream.Title, _stream.Artist);
            if (!_stream.Whole) { Long.Add(_path); Coming.Remove(_path); }
            _clip = Made.Add(AudioClip.Create("Map " + _name, _stream.Room, _stream.Channels, _stream.Rate, false));
            _clip.hideFlags = HideFlags.DontSave;
            _bridge = new Il2CppStructArray<float>((_stream.Whole ? _stream.Room : SongStream.Piece) * _stream.Channels);
        }
        if (On)
        {
            _stream.At(_source.timeSamples);
            if (_stream.Over) { Over = true; _source.Stop(); return; }
            if (_stream.Missed > 0 && !_missed)
            {
                _missed = true;
                Plugin.L.LogInfo($"'{_name}' skipped: the game stood still for too long.");
            }
        }
        if (_stream.Take(out var samples, out int at))
        {
            Copy(samples, _bridge);
            _clip.SetData(_bridge, at);
            _stream.Give(samples);
        }
        if (Failed() || On || !_stream.Begun) return;
        var (rate, channels, seconds) = (_stream.Rate, _stream.Channels, _stream.Length / (double)_stream.Rate);
        bool whole = _stream.Whole;
        if (whole)
        {
            Short[_path] = _clip;
            Coming.Remove(_path);
            _stream = null;
            _bridge = null;
        }
        Start(_clip, !whole || _loop);
        Plugin.L.LogInfo($"'{_name}' begins: {System.IO.Path.GetFileName(_path)}, {(int)seconds / 60}:{(int)seconds % 60:00}, {channels} channels, {rate} Hz.");
    }

    private bool Failed()
    {
        if (_stream.Problem is null) return false;
        Problem = _stream.Problem;
        Coming.Remove(_path);
        return true;
    }

    /// <summary>A short sound from a file at once, for something of the game's own to play. Of a long one only the first 20 seconds.</summary>
    public static AudioClip Whole(string path)
    {
        if (Short.TryGetValue(path, out var have) && Util.Alive(have)) return have;
        var file = SongFile.Open(System.IO.File.ReadAllBytes(path), path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase));
        int length = (int)Math.Min(file.Length, SongStream.ShortSeconds * (long)file.Rate), n = 0;
        if (length <= 0) throw new SongException("there is nothing in it");
        var samples = new float[length * file.Channels];
        while (n < length && file.Read(samples, n * file.Channels, length - n) is > 0 and var more) n += more;
        var clip = Made.Add(AudioClip.Create("Map " + System.IO.Path.GetFileNameWithoutExtension(path), length, file.Channels, file.Rate, false));
        clip.hideFlags = HideFlags.DontSave;
        var bridge = new Il2CppStructArray<float>(samples.Length);
        Copy(samples, bridge);
        clip.SetData(bridge, 0);
        if (length == file.Length) Short[path] = clip;
        return clip;
    }

    private static unsafe void Copy(float[] from, Il2CppStructArray<float> to)
    {
        int n = Math.Min(from.Length, to.Length);
        fixed (float* p = from) Buffer.MemoryCopy(p, (byte*)to.Pointer + 4 * IntPtr.Size, n * 4L, n * 4L);
    }
}
