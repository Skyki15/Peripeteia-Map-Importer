using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// The lifts of the map in the game: they move, take her and what lies on them along, and wait while somebody is in
/// their way. Where they go is up to <see cref="LiftPlan"/>.
/// </summary>
internal static class Lifts
{
    private sealed class Lift
    {
        public Part Part;
        public LiftPlan Plan;
        /// <summary>Everything that rides along hangs from this. It is where the map is, raised by the lift's height.</summary>
        public Transform Mover;
        public AudioSource Sound;
        public readonly List<Rigidbody> Load = new();
        public float LookAgain;
        public bool Runs, Waits;
        public float Until, Stuck; // something was in its way: when it tries again, and at which height that was
    }

    private static readonly List<Lift> All = new();
    private static EnemyController[] _npcs = Array.Empty<EnemyController>();
    private static float _look;
    private static int _frame;

    public static bool Any => All.Count > 0;

    public static void Clear()
    {
        All.Clear();
        _npcs = Array.Empty<EnemyController>();
        _look = 0f;
    }

    // ------------------------------------------------------------------ building

    /// <summary>What the lift itself hangs from. <paramref name="was"/>: how it was in the save, if there is one.</summary>
    public static Transform Add(Part p, Transform root, LiftKept was)
    {
        var plan = new LiftPlan(p.Thing.Text("distance", "128"), World.UnitsPerMetre, p.Thing.Num("speed", 64f) / (float)World.UnitsPerMetre, p.Thing.Num("wait", -1f));
        if (was is not null) plan.Back(was);
        var go = new GameObject("Lift");
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(0f, plan.At, 0f);
        All.Add(new Lift { Part = p, Plan = plan, Mover = go.transform });
        return go.transform;
    }

    /// <summary>The lift is there: its sound, and NPCs walk around it.</summary>
    public static void Ready(Part p, GameObject go)
    {
        if (Of(p) is not { } l) return;
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.spatialBlend = 1f;
        s.minDistance = 3f;
        s.maxDistance = 40f;
        s.loop = true;
        s.volume = 0f;
        s.clip = Sounds.Find("elevator");
        l.Sound = s;

        var block = go.AddComponent<NavMeshObstacle>();
        var d = p.Shape;
        block.shape = NavMeshObstacleShape.Box;
        block.center = new Vector3((d.Min[0] + d.Max[0]) / 2, (d.Min[1] + d.Max[1]) / 2, (d.Min[2] + d.Max[2]) / 2);
        block.size = new Vector3(d.Max[0] - d.Min[0], d.Max[1] - d.Min[1], d.Max[2] - d.Min[2]);
        block.carving = true;
        block.carveOnlyStationary = true;
    }

    /// <summary>What a button or lamp with this lift's name in its "lift" hangs from, or null.</summary>
    public static Transform Under(string name) => name.Length == 0 ? null : All.Find(l => Parts.Named(l.Part.Thing, name))?.Mover;

    private static Lift Of(Part p) => All.Find(l => l.Part == p);

    public static LiftKept Keep(Part p) => Of(p)?.Plan.Keep();

    // ------------------------------------------------------------------ calling

    /// <summary>A button, a trigger, or (null) a talk, a death and the like has called this name. Says how many lifts have it.</summary>
    public static int SetOff(string name, Part by)
    {
        int n = 0;
        foreach (var l in All)
        {
            if (!Parts.Named(l.Part.Thing, name)) continue;
            n++;
            // Beside the shaft it calls the lift to its own floor. The lift's floors are counted from its underside.
            if (by is null) l.Plan.Next();
            else if (by.Thing.Num("floor", 0f) >= 1f) l.Plan.Floor((int)by.Thing.Num("floor", 1f));
            else if (by.IsButton && string.Equals(by.Thing.Text("lift"), name, StringComparison.OrdinalIgnoreCase)) l.Plan.Next();
            else l.Plan.Call((by.IsButton ? by.Thing.At.y - 1.2f : by.Area.Min[1]) - l.Part.Area.Min[1]);
            Plugin.L.LogInfo($"The lift '{name}' at {l.Plan.At:0.0} m goes to {l.Plan.Floors[l.Plan.To]:0.0} m, floor {l.Plan.To + 1} of {l.Plan.Floors.Length}.");
        }
        return n;
    }

    // ------------------------------------------------------------------ every frame

    /// <summary>
    /// After the game has moved her by <paramref name="flat"/> along the ground. <paramref name="may"/>: she can be taken
    /// along, so she isn't jumping, climbing or swimming.
    /// </summary>
    public static void With(CharacterController her, bool may, Vector3 flat)
    {
        _frame = Time.frameCount;
        Go(her, may, flat);
    }

    /// <summary>The game hasn't moved her, in this frame or the one before (she's dead, say): the lifts go on.</summary>
    public static void Alone(Transform player)
    {
        if (!Any || Time.frameCount - _frame <= 1) return;
        var cc = Util.Alive(player) ? player.GetComponent<CharacterController>() : null;
        Go(Util.Alive(cc) && cc.enabled ? cc : null, true, Vector3.zero);
    }

    private static void Go(CharacterController her, bool may, Vector3 flat)
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            foreach (var l in All)
                if (Util.Alive(l.Sound) && l.Sound.isPlaying) l.Sound.Pause();
            return;
        }
        foreach (var l in All)
        {
            float step = Time.time < l.Until ? 0f : l.Plan.Step(dt);
            bool runs = step != 0f && Run(l, step, her, may, flat);
            Hum(l, runs, dt);
            if (runs != l.Runs && !runs && !l.Plan.Moving) Plugin.L.LogInfo($"The lift '{l.Part.Thing.Text("targetname")}' has arrived at {l.Plan.At:0.0} m.");
            l.Runs = runs;
        }
    }

    /// <summary>One step of a lift. False: something is in its way.</summary>
    private static bool Run(Lift l, float step, CharacterController her, bool may, Vector3 flat)
    {
        var area = l.Part.Area;
        float at = l.Plan.At, top = 0f, half = 0f;
        bool on = false;
        if (her is not null)
        {
            half = her.height / 2f - her.center.y + her.skinWidth;
            var p = her.transform.position;
            // Down only while she stands on it. Up it also pushes her when she's in the air: its floor can overtake her.
            on = (may || step > 0f) && LiftPlan.Carries(area, at, step, p.x, p.y - half, p.z, her.radius, out top);
        }
        if (step < 0f && Npc(area, at, step)) return Wait(l, "an NPC");

        // Upward she goes first, so that it doesn't come up into her feet. Her last step is always the game's own one: the
        // game takes her speed from it, and whether she stands on something.
        bool with = false;
        if (her is not null && step < 0f && !on)
        {
            var p = her.transform.position;
            float down = LiftPlan.Pushes(area, at, step, p.x, p.y, p.y + half, p.z, her.radius);
            if (down > 0f)
            {
                with = true;
                if (flat != Vector3.zero) her.Move(-flat);
                her.Move(new Vector3(0f, -down, 0f));
                if (p.y - her.transform.position.y < down - 0.002f)
                {
                    Stand(her, flat);
                    return Wait(l, "she");
                }
            }
        }
        if (on && step > 0f)
        {
            float want = top + step - (her.transform.position.y - half);
            if (want > 0f)
            {
                with = true;
                if (flat != Vector3.zero) her.Move(-flat);
                float from = her.transform.position.y;
                her.Move(new Vector3(0f, want, 0f));
                float got = her.transform.position.y - from;
                if (got < want - 0.002f)
                {
                    her.Move(new Vector3(0f, -got, 0f));
                    Stand(her, flat);
                    return Wait(l, "a ceiling above her");
                }
            }
        }
        l.Plan.Move(step);
        if (Math.Abs(l.Plan.At - l.Stuck) > 0.1f) l.Waits = false;
        l.Mover.localPosition = new Vector3(0f, l.Plan.At, 0f);
        Load(l, step);
        Physics.SyncTransforms();
        if (on && step < 0f)
        {
            with = true;
            if (flat != Vector3.zero) her.Move(-flat);
            her.Move(new Vector3(0f, step, 0f));
        }
        if (with) Stand(her, flat);
        return true;
    }

    private static void Stand(CharacterController her, Vector3 flat) => her.Move(flat + new Vector3(0f, -0.01f, 0f));

    private static bool Wait(Lift l, string who)
    {
        l.Plan.Hold();
        l.Until = Time.time + 0.5f;
        l.Stuck = l.Plan.At;
        if (!l.Waits) Plugin.L.LogInfo($"The lift '{l.Part.Thing.Text("targetname")}' waits at {l.Plan.At:0.0} m: {who} is in its way.");
        l.Waits = true;
        return false;
    }

    /// <summary>Is a living NPC under it?</summary>
    private static bool Npc(Area area, float at, float step)
    {
        if (Time.time >= _look)
        {
            _look = Time.time + 1f;
            _npcs = Object.FindObjectsOfType<EnemyController>();
        }
        foreach (var n in _npcs)
        {
            if (!Util.Alive(n)) continue;
            var p = n.transform.position; // its middle
            if (LiftPlan.Pushes(area, at, step, p.x, p.y, p.y + 0.9f, p.z, 0.3f) > 0f && !Things.Dead(n.gameObject)) return true;
        }
        return false;
    }

    /// <summary>What lies on it goes along: items, furniture, bodies.</summary>
    private static void Load(Lift l, float step)
    {
        if (Time.time >= l.LookAgain)
        {
            l.LookAgain = Time.time + 0.25f;
            l.Load.Clear();
            float[] a = l.Part.Area.Min, b = l.Part.Area.Max;
            float y = l.Plan.At - step; // where it was, so where they lie
            var mid = new Vector3((a[0] + b[0]) / 2f, (a[1] + b[1] + 1f) / 2f + y, (a[2] + b[2]) / 2f);
            var size = new Vector3(b[0] - a[0], b[1] - a[1] + 1f, b[2] - a[2]);
            var seen = new HashSet<IntPtr>();
            foreach (var c in Physics.OverlapBox(mid, size / 2f, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
            {
                var body = Util.Alive(c) ? c.attachedRigidbody : null;
                if (!Util.Alive(body) || body.isKinematic || !seen.Add(body.Pointer)) continue;
                // On it, not under it.
                var p = body.transform.position;
                if (l.Part.Area.Floor(p.x, p.z, 0.05f, p.y - y - 3f, p.y - y + 0.1f, out _)) l.Load.Add(body);
            }
        }
        foreach (var body in l.Load)
            if (Util.Alive(body) && !body.isKinematic) body.transform.position += new Vector3(0f, step, 0f);
    }

    private static void Hum(Lift l, bool runs, float dt)
    {
        var s = l.Sound;
        if (!Util.Alive(s) || !Util.Alive(s.clip)) return;
        if (!runs && !s.isPlaying) return;
        if (!s.isPlaying)
        {
            Sounds.Match(s);
            s.Play();
        }
        s.volume = Mathf.MoveTowards(s.volume, runs ? 0.6f : 0f, dt * 3f);
        if (!runs && s.volume <= 0f) s.Stop();
    }
}
