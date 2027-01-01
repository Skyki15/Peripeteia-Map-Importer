using System;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// Climbing and swimming in the game: <see cref="Moves"/> decides, this hands it her position and keys around the game's
/// own movement and carries out what it says. Lifts take her along right after that (see <see cref="Lifts"/>).
/// </summary>
internal static class Walk
{
    private static readonly Moves M = new();
    private static Vector3 _before;
    private static bool _ready;
    private static Moves.How _was;

    public static void Clear()
    {
        M.Reset();
        _ready = false;
        _was = Moves.How.Free;
    }

    public static void Ladder(Area a) => M.Ladders.Add(a);
    public static void Water(Area a) => M.Waters.Add(a);

    /// <summary>Before the game moves her: no falling while she climbs or swims.</summary>
    public static void Before(PlayerMovement pm)
    {
        _ready = false;
        if (!M.Any && !Lifts.Any || !Util.Alive(pm.attachedCC) || !pm.attachedCC.enabled) return;
        _before = pm.attachedCC.transform.position;
        _ready = true;
        float dt = Time.deltaTime;
        if (M.Now == Moves.How.Ladder)
        {
            // The game holds her like this for a moment when she lets go of a ledge. She jumps off as from the ground.
            pm.ledgeFallProtect = 0.2f;
            pm.droptimer = 0.2f; // no grabbing of ledges on the way
            pm.dropping = true;
            pm.canJump = true;
        }
        else if (M.Now == Moves.How.Water)
        {
            pm.vSpeedVal = -2f * Physics.gravity.y * dt; // what the game takes off again
            pm.attachedCCvelocity = 0f;
            pm.canJump = M.AtSurface;
        }
        else if (M.Deep > -1f && pm.vSpeedVal < -7f)
        {
            // Falling into water that isn't deep enough to swim yet.
            pm.vSpeedVal = -7f;
            pm.attachedCCvelocity = Math.Max(pm.attachedCCvelocity, -7f);
        }
        if (M.Now != Moves.How.Free) pm.possibleDamage = 0f;
    }

    public static void After(PlayerMovement pm)
    {
        if (!_ready) return;
        _ready = false;
        var cc = pm.attachedCC;
        if (!Util.Alive(cc) || !cc.enabled) return;
        var at = cc.transform.position;
        var step = at - _before;
        if (step.sqrMagnitude > 4f) step = Vector3.zero; // somebody put her elsewhere
        var cam = Camera.main;
        var look = Util.Alive(cam) ? cam.transform.forward : cc.transform.forward;
        bool can = pm.canMove;
        var b = new Moves.Body
        {
            X = at.x, Y = at.y, Z = at.z,
            Half = cc.height / 2f - cc.center.y + cc.skinWidth,
            Radius = cc.radius,
            StepX = step.x, StepZ = step.z,
            Fall = pm.vSpeedVal,
            OnGround = pm.IsOnGround, Jumping = pm.IsJumping, Hanging = pm.LedgeGrab
        };
        var w = new Moves.Wish
        {
            Forward = can ? Axis(pm.verticalBind) : 0f,
            Right = can ? Axis(pm.horizontalBind) : 0f,
            Up = can && pm.jumpBind.down(),
            Down = can && pm.crouchBind.down(),
            LookX = look.x, LookY = look.y, LookZ = look.z
        };
        float fall = b.Fall;
        var (x, y, z) = M.Step(b, w, Time.deltaTime);
        if (x != 0f || y != 0f || z != 0f)
        {
            // The game takes her speed, for her legs and more, from her last move: so it's the whole step once more, not
            // just what is changed about it.
            var flat = new Vector3(step.x, 0f, step.z);
            if (flat != Vector3.zero) cc.Move(-flat);
            cc.Move(flat + new Vector3(x, y, z));
        }
        if (Lifts.Any) Lifts.With(cc, M.Now == Moves.How.Free && !b.Jumping && !b.Hanging, new Vector3(step.x + x, 0f, step.z + z));
        if (M.Now == _was) return;

        if (_was == Moves.How.Ladder)
        {
            pm.ledgeFallProtect = 0f;
            pm.droptimer = 0f;
            pm.dropping = false;
            if (!pm.IsJumping) pm.vSpeedVal = 0f;
        }
        if (M.Now != Moves.How.Free)
        {
            pm.vSpeedVal = 0f;
            pm.attachedCCvelocity = 0f;
            pm.possibleDamage = 0f;
            pm.jumpTime = 0f;
        }
        if (M.Now == Moves.How.Water && _was == Moves.How.Free) Sounds.Play(at, Mathf.Clamp(0.25f - fall * 0.08f, 0.25f, 1f), "waterSplash");
        Plugin.L.LogInfo($"She is {(M.Now == Moves.How.Free ? "free again" : M.Now == Moves.How.Ladder ? "on a ladder" : "swimming")} at {at.x:0.#} {at.y:0.#} {at.z:0.#}{(M.Now != Moves.How.Free ? $", came with {fall:0.#} m/s" : "")}.");
        _was = M.Now;
    }

    /// <summary>A movement axis from its keys (-1, 0, 1), or from the game's value (controllers).</summary>
    private static float Axis(Axisbind a)
    {
        if (a is null) return 0f;
        float v = (Held(a.pos) ? 1f : 0f) - (Held(a.neg) ? 1f : 0f);
        if (v != 0f) return v;
        float g = a.getValue();
        return Math.Abs(g) > 0.35f ? Math.Sign(g) : 0f;
    }

    private static bool Held(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<KeyCode> keys)
    {
        if (keys is null) return false;
        for (int i = 0; i < keys.Length; i++)
            if (keys[i] != KeyCode.None && Input.GetKey(keys[i])) return true;
        return false;
    }
}
