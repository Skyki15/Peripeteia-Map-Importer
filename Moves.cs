using System;
using System.Collections.Generic;

namespace MapImporter;

/// <summary>
/// How she climbs ladders and swims: the game has neither. It lets the game move her as always and says what has to be
/// changed about that step. Only numbers in here, so it can be tried out without the game.
/// </summary>
internal sealed class Moves
{
    public enum How { Free, Ladder, Water }

    /// <summary>Her, after the game's own step.</summary>
    public struct Body
    {
        public float X, Y, Z;          // her middle
        public float Half, Radius;     // from her middle to her feet, and how wide she is
        public float StepX, StepZ;     // how far the game has just moved her sideways
        public float Fall;             // her speed up or down
        public bool OnGround, Jumping, Hanging;
    }

    /// <summary>What the player wants.</summary>
    public struct Wish
    {
        public float Forward, Right;       // -1 to 1
        public bool Up, Down;              // jump and crouch are held
        public float LookX, LookY, LookZ;  // where she looks, one metre long
    }

    private const float ClimbSpeed = 3f, SlideSpeed = 6f, SwimSpeed = 2.4f;
    private const float Reach = 0.3f;    // how far from a ladder she can hold on to it, from her side
    private const float Over = 0.12f;    // her feet may go so far above a ladder's top, to step off it
    private const float Rest = 0.35f;    // floating, her middle is so far under the surface

    public readonly List<Area> Ladders = new(), Waters = new();
    public How Now { get; private set; }
    /// <summary>How far her middle is under the surface.</summary>
    public float Deep { get; private set; } = float.MinValue;
    /// <summary>In the water, close enough to its surface to jump out.</summary>
    public bool AtSurface => Now == How.Water && Deep < 0.6f;
    public bool Any => Ladders.Count > 0 || Waters.Count > 0;

    private float _notBefore, _speed;

    /// <summary>What to move her by on top of the game's step.</summary>
    public (float x, float y, float z) Step(in Body b, in Wish w, float dt)
    {
        _notBefore -= dt;
        if (dt <= 0f) return (0, 0, 0);
        float feet = b.Y - b.Half, head = b.Y + b.Half;

        Deep = float.MinValue;
        foreach (var a in Waters)
            if (a.Surface(b.X, feet, head, b.Z, out float s)) Deep = Math.Max(Deep, s - b.Y);

        if (Now != How.Free && b.Jumping)
        {
            Now = How.Free;
            _notBefore = 0.4f; // away from it first
        }
        if (Now != How.Free && b.Hanging) Now = How.Free;

        // Where she wants to go, flat on the ground.
        float flat = (float)Math.Sqrt(w.LookX * w.LookX + w.LookZ * w.LookZ);
        float fx = flat > 1e-3f ? w.LookX / flat : 0, fz = flat > 1e-3f ? w.LookZ / flat : 0;
        float wx = fx * w.Forward + fz * w.Right, wz = fz * w.Forward - fx * w.Right;
        float l = (float)Math.Sqrt(wx * wx + wz * wz);
        if (l > 1f) { wx /= l; wz /= l; }

        if (!b.Hanging && Climb(b, w, feet, head, fx, fz, wx, wz, dt, out var climb)) return climb;
        if (!b.Hanging && Swim(b, w, dt, out var swim)) return swim;
        // Wading: the water holds her back.
        if (Now == How.Free && b.OnGround && Deep > -b.Half + 0.4f) return (-0.3f * b.StepX, 0, -0.3f * b.StepZ);
        return (0, 0, 0);
    }

    private bool Climb(in Body b, in Wish w, float feet, float head, float fx, float fz, float wx, float wz, float dt, out (float, float, float) move)
    {
        move = (0, 0, 0);
        bool there = false;
        float tx = 0, tz = 0, gap = float.MaxValue, top = 0;
        foreach (var a in Ladders)
        {
            if (!a.Beside(b.X, feet, head, b.Z, b.Radius + Reach, Over + 0.03f, out float x, out float z, out float g, out float t, out _) || g >= gap) continue;
            there = true;
            (tx, tz, gap, top) = (x, z, g, t);
        }
        if (!there)
        {
            if (Now == How.Ladder) Now = How.Free;
            return false;
        }

        float into = wx * tx + wz * tz, facing = fx * tx + fz * tz;
        if (Now != How.Ladder)
        {
            if (_notBefore > 0f || w.Down) return false;
            bool wants = b.OnGround ? into > 0.3f && top > feet + 0.6f && w.LookY > -0.6f
                : Now == How.Water || Deep > 0f ? into > 0.3f && top > feet + 0.6f
                : b.Fall <= 0.5f && feet < top + 0.05f;
            if (!wants) return false;
            Now = How.Ladder;
        }

        // Toward it is up, away from it is down; the other way round while she looks down at it.
        float up = facing > 0.3f && w.LookY < -0.6f ? -into : into;
        float v = w.Down ? -SlideSpeed : up * ClimbSpeed;
        if (b.OnGround && v <= 0f)
        {
            Now = How.Free;
            return false;
        }
        if (v > 0f) v = Math.Max(0f, Math.Min(v, (top + Over - feet) / dt));

        // The game's step may take her along the ladder, but not away from it. If she isn't right at it, she comes closer.
        float away = -(b.StepX * tx + b.StepZ * tz), closer = away > 0f ? away : 0f;
        if (gap > b.Radius + 0.12f) closer += Math.Min(gap - b.Radius - 0.1f, 2f * dt);
        move = (tx * closer, v * dt, tz * closer);
        return true;
    }

    private bool Swim(in Body b, in Wish w, float dt, out (float, float, float) move)
    {
        move = (0, 0, 0);
        if (Now != How.Water)
        {
            if (_notBefore > 0f || Deep < (b.OnGround ? Rest + 0.05f : 0.1f)) return false;
            Now = How.Water;
            _speed = Math.Clamp(b.Fall, -7f, 0f);
        }
        else if (Deep < -0.3f || b.OnGround && Deep < Rest - 0.05f && !w.Up)
        {
            Now = How.Free;
            return false;
        }

        float want = (w.Up ? 1f : 0f) - (w.Down ? 1f : 0f) + w.Forward * w.LookY;
        // Nothing pressed: up to the surface, slowly. Swimming flat along it, she stays on it.
        float to = Math.Abs(want) > 0.15f ? Math.Clamp(want, -1f, 1f) * SwimSpeed : Math.Clamp((Deep - Rest) * 2f, -0.9f, 0.9f);
        // Something at the surface is in her way, a step or an edge: she pushes herself up a little.
        bool blocked = Deep < 0.6f && Math.Abs(w.Forward) + Math.Abs(w.Right) > 0.5f && w.LookY > -0.5f
            && b.StepX * b.StepX + b.StepZ * b.StepZ < 0.25f * dt * dt;
        if (blocked && !w.Down) to = 1.2f;
        // Out of the water only by jumping or up a bank.
        if (to > 0f) to = Math.Min(to, Math.Max(0f, (Deep - (blocked ? -0.25f : Rest - 0.15f)) * 5f));
        _speed += Math.Clamp(to - _speed, -12f * dt, 12f * dt);
        move = (-0.4f * b.StepX, _speed * dt, -0.4f * b.StepZ);
        return true;
    }

    public void Reset()
    {
        Ladders.Clear();
        Waters.Clear();
        Now = How.Free;
        Deep = float.MinValue;
        _notBefore = _speed = 0f;
    }
}
