using System.Collections.Generic;

namespace MapImporter;

/// <summary>
/// Which song is on: the last one a trigger, button or talk has set off, as long as it lasts. Without one, that of the
/// area she has come into last, of those she's in. Outside of them the map's own.
/// </summary>
internal sealed class MusicPlan<T> where T : class
{
    private readonly List<T> _areas = new(), _called = new();

    public T Map;
    public IReadOnlyList<T> Called => _called;
    public T Now => _called.Count > 0 ? _called[^1] : _areas.Count > 0 ? _areas[^1] : Map;

    public void Area(T song, bool inside)
    {
        if (!inside) _areas.Remove(song);
        else if (!_areas.Contains(song)) _areas.Add(song);
    }

    public void Call(T song)
    {
        _called.Remove(song);
        _called.Add(song);
    }

    public bool IsOn(T song) => _called.Contains(song);
    public bool End(T song) => _called.Remove(song);
    public void EndAll() => _called.Clear();
}

/// <summary>
/// Which of a sound's songs is on. With a button it's like on a radio: every press goes on to the next one, after the last
/// it's off. Triggers and talks only switch it on. A sound that is heard once takes the next one every time.
/// </summary>
internal sealed class Dial
{
    private readonly bool _loop;
    private bool _heard;

    public Dial(int songs, bool loop, bool on) => (Songs, _loop, On, _heard) = (songs, loop, on && songs > 0, on);

    public int Songs { get; private set; }
    public int At { get; private set; }
    public bool On { get; private set; }

    public void Call(bool button)
    {
        if (Songs == 0) return;
        if (!_loop) (At, On, _heard) = (_heard ? (At + 1) % Songs : At, true, true);
        else if (!On) (At, On) = (0, true);
        else if (button && ++At >= Songs) (At, On) = (0, false);
    }

    public void Off() => On = false;

    /// <summary>For a save: 0 is off, 1 the first song.</summary>
    public int Kept
    {
        get => On ? At + 1 : 0;
        set => (At, On) = value > 0 && value <= Songs ? (value - 1, true) : (0, value > 0 && Songs > 0);
    }

    /// <summary>This one can't be played after all: the next one takes its place.</summary>
    public void Drop(int song)
    {
        Songs--;
        if (song < At) At--;
        if (At >= Songs) At = 0;
        if (Songs == 0) On = false;
    }
}
