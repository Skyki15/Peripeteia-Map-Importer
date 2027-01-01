using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MapImporter;

/// <summary>
/// A lift: its floors, where it is and where it's going. Only numbers in here, so it can be tried out without the game.
/// Heights are metres above where the lift is drawn in the map.
/// </summary>
internal sealed class LiftPlan
{
    private const float Pull = 1.5f; // how fast it gets faster and slower, metres a second every second

    /// <summary>Where it stops, the lowest first. One of them is where it's drawn.</summary>
    public readonly float[] Floors;
    private readonly int _home;
    private readonly float _speed, _wait;

    public float At { get; private set; }
    /// <summary>The floor it's at or going to.</summary>
    public int To { get; private set; }
    /// <summary>With several floors: it goes up until the last one, then down again.</summary>
    private bool _up = true;
    private float _now;       // its speed right now
    private float _back = -1f; // seconds until it goes back by itself

    public bool Moving => At != Floors[To];

    /// <summary><paramref name="floors"/>: how far up it goes, "128" or "128; 256", below 0 is down.</summary>
    public LiftPlan(string floors, double unitsPerMetre, float speed, float wait)
    {
        var all = new List<float> { 0f };
        foreach (var part in (floors ?? "").Split(new[] { ';', ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double u) && !double.IsNaN(u) && !double.IsInfinity(u)) all.Add((float)(u / unitsPerMetre));
        if (all.Count == 1) all.Add((float)(128 / unitsPerMetre));
        // Two floors in almost the same place are one.
        all.RemoveAll(f => f != 0f && Math.Abs(f) < 0.01f);
        all.Sort();
        Floors = all.Where((f, i) => i == 0 || f - all[i - 1] >= 0.01f).ToArray();
        _home = Array.IndexOf(Floors, 0f);
        To = _home;
        _speed = Math.Max(0.1f, speed > 0f ? speed : 2f);
        _wait = wait;
    }

    /// <summary>On to the next floor: what a button inside of it does, or a talk. On its way it goes on.</summary>
    public void Next()
    {
        if (Moving || Floors.Length < 2) return;
        if (To == Floors.Length - 1) _up = false;
        else if (To == 0) _up = true;
        Go(To + (_up ? 1 : -1));
    }

    /// <summary>To the floor at this height, or on to the next one if it's there already: a button or trigger beside it.</summary>
    public void Call(float height)
    {
        int near = 0;
        for (int i = 1; i < Floors.Length; i++)
            if (Math.Abs(Floors[i] - height) < Math.Abs(Floors[near] - height)) near = i;
        if (near == To && !Moving) Next();
        else Go(near);
    }

    /// <summary>To a floor by its number, 1 is the lowest.</summary>
    public void Floor(int number) => Go(Math.Clamp(number, 1, Floors.Length) - 1);

    private void Go(int floor)
    {
        if (floor != To) _back = -1f;
        To = floor;
    }

    /// <summary>
    /// How far it would go now. Nothing has happened yet: whether the way is free is up to the caller, who then says
    /// <see cref="Move"/> or <see cref="Hold"/>.
    /// </summary>
    public float Step(float dt)
    {
        if (dt <= 0f) return 0f;
        if (!Moving)
        {
            _now = 0f;
            if (_wait > 0f && To != _home)
            {
                if (_back < 0f) _back = _wait;
                else if ((_back -= dt) <= 0f) { Go(_home); _back = -1f; }
            }
            return 0f;
        }
        float left = Floors[To] - At, way = Math.Sign(left);
        // Called to the other side on its way: it stops first.
        float now = _now * way;
        float most = Math.Min(_speed, (float)Math.Sqrt(2f * Pull * Math.Abs(left)) + 0.05f);
        now = Math.Min(now + Pull * dt, most);
        _now = now * way;
        float step = _now * dt;
        if (now > 0f && Math.Abs(step) >= Math.Abs(left)) return left;
        // Called back just before its last floor, it doesn't roll past it.
        return Math.Clamp(At + step, Floors[0], Floors[^1]) - At;
    }

    public void Move(float step)
    {
        At += step;
        if (Math.Abs(At - Floors[To]) > 1e-4f) return;
        At = Floors[To];
        _now = 0f;
    }

    /// <summary>Somebody is in the way.</summary>
    public void Hold() => _now = 0f;

    public LiftKept Keep() => new() { At = At, To = To, Up = _up, Back = _back };

    /// <summary>As it was in a save. The map may have other floors by now.</summary>
    public void Back(LiftKept k)
    {
        To = Math.Clamp(k.To, 0, Floors.Length - 1);
        At = Math.Clamp(k.At, Floors[0], Floors[^1]);
        _up = k.Up;
        _back = k.Back;
        _now = 0f;
    }

    // ------------------------------------------------------------------ who is on it, and who is in its way

    private const float Gap = 0.12f;  // her feet may be so far above it, and she still stands on it
    private const float Sunk = 0.35f; // and so far in it: it has come up under her

    /// <summary>
    /// Somebody with their feet here stands on the lift while it is at this height, or it reaches their feet with this
    /// step up.
    /// </summary>
    public static bool Carries(Area lift, float at, float step, float x, float feet, float z, float radius, out float top)
    {
        bool on = lift.Floor(x, z, radius, feet - at - Math.Max(Gap, step), feet - at + Sunk, out top);
        top += at;
        return on;
    }

    /// <summary>
    /// How far down somebody with their middle and head here has to go for the lift to come down that far, 0: it doesn't
    /// touch them. It can be the lift they're under, or the roof of the one they're in.
    /// </summary>
    public static float Pushes(Area lift, float at, float step, float x, float middle, float head, float z, float radius) =>
        step < 0f && lift.Roof(x, z, radius, middle - at, out float under) ? Math.Max(0f, head - (under + at + step)) : 0f;
}
