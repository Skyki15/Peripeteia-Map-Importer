using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// The game's own furniture (the entity "furniture"), as far as the arena has it loaded. Each piece stands upright with the
/// middle of its bottom on the point in the map and its front to the point's angle, however the game's own copy lies.
/// </summary>
internal static class Furniture
{
    private sealed class Kind
    {
        /// <summary>In the editor's list, and what the game calls it.</summary>
        public readonly string Name, Own;
        /// <summary>What brings its front forward, in degrees to the right.</summary>
        public readonly float Front;
        /// <summary>It only stands there: the car is a bomb of the story's, the computer has nothing to open.</summary>
        public readonly bool Still;
        public GameObject Source;
        public Kind(string name, string own, float front = 0f, bool still = false) => (Name, Own, Front, Still) = (name, own, front, still);
    }

    /// <summary>What the game calls the one she can hack, if the map has a password for it.</summary>
    private const string Computer = "Computer";

    // Tools/MapImporter/make reads the names from here, for the editors' lists.
    private static Kind[] Kinds() => new Kind[]
    {
        new("Cardboard box", "CardboardBox"),
        new("Crate", "Crate"),
        new("Breakable crate", "crate breakable"),
        new("Exploding barrel", "barrel"),
        new("Locker", "Item Locker"),
        new("Table", "karab_remake_table"),
        new("Chair", "chairMedium1", -90f),
        new("Low chair", "chairLow1", -90f),
        new("Armchair", "chairLow2"),
        new("Computer", "Computer", 0f, true),
        new("Car", "lada", 90f, true)
    };

    /// <summary>What the game can save of it, for the list of what a save brings back.</summary>
    public static IEnumerable<GameObject> Saved() => Loaded(Kinds()).Where(k => !k.Still && Util.Alive(k.Source)).Select(k => k.Source);

    /// <summary>Finds the game's copies: those not in the level, or the breakable crate, which only the arena itself has.</summary>
    private static Kind[] Loaded(Kind[] kinds, Transform root = null)
    {
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<SaveSystemComponent>()))
        {
            var s = o?.TryCast<SaveSystemComponent>();
            if (!Util.Alive(s)) continue;
            var go = s.gameObject;
            if (go.scene.IsValid()) continue;
            string own = go.name.Trim();
            var kind = Array.Find(kinds, k => k.Own == own);
            if (kind is null || Util.Alive(kind.Source) || !Util.Alive(go.GetComponentInChildren<BoxCollider>(true))) continue;
            // The barrel hangs in an empty one of the same name.
            var above = go.transform.parent;
            if (above != null && (above.parent != null || above.name.Trim() != own)) continue;
            kind.Source = go;
        }
        if (root != null)
            foreach (var go in root.gameObject.scene.GetRootGameObjects())
            {
                string own = go.name;
                int more = own.IndexOf(" (", StringComparison.Ordinal);
                if (more > 0) own = own.Substring(0, more);
                var kind = Array.Find(kinds, k => k.Own == own);
                if (kind is not null && !Util.Alive(kind.Source) && !go.activeSelf) kind.Source = go;
            }
        return kinds;
    }

    public static void Put(Level level, List<Thing> things, Transform root)
    {
        var wanted = things.Where(t => t.Is("furniture")).ToList();
        if (wanted.Count == 0) return;
        var kinds = Loaded(Kinds(), root);
        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<Thing, string> names = null;
        int put = 0;
        foreach (var t in wanted)
        {
            string name = t.Text("name", "Crate");
            var kind = Array.Find(kinds, k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (kind is null || !Util.Alive(kind.Source)) { unknown.Add(name); continue; }
            try
            {
                var (at, turn) = Spot(t, kind);
                var go = Object.Instantiate(kind.Source.Cast<Object>(), at, turn)?.TryCast<GameObject>();
                if (!Util.Alive(go)) continue;
                go.name = kind.Own;
                Things.Placed.Add((t, go));
                bool hack = kind.Own == Computer && Hacks.Wanted(t);
                if (kind.Still) Quiet(go, hack);
                Block(go);
                if (!go.activeSelf) go.SetActive(true);
                if (hack) Util.Try("A computer", () => Hacks.Add(t, (names ??= Things.Names(level))[t], go, false, () => Parts.SetOff(t.Text("target"))));
                else Util.Try("What is in a piece of furniture", () => Boxes.Come(t, go));
                put++;
            }
            catch (Exception e) { Util.Warn("furniture " + name, e); }
        }
        Plugin.L.LogInfo($"Furniture: {put} of {wanted.Count} placed.");
        if (unknown.Count > 0)
            Plugin.L.LogWarning($"{level.Entry.Name}: no furniture called {string.Join(", ", unknown)}. There are: {string.Join(", ", kinds.Where(k => Util.Alive(k.Source)).Select(k => k.Name))}.");
    }

    /// <summary>Where the map has it, and how it's turned there.</summary>
    private static (Vector3 at, Quaternion turn) Spot(Thing t, Kind kind)
    {
        var (upright, box) = Stand(kind);
        var turn = t.Turn;
        // A finger above the point, so that nothing starts out inside the floor.
        return (t.At + Vector3.up * 0.02f - turn * new Vector3(box.center.x, box.min.y, box.center.z), turn * upright);
    }

    /// <summary>Where a piece stands right now, for a save.</summary>
    public static float[] Place(GameObject go)
    {
        var (at, turn) = (go.transform.position, go.transform.rotation);
        return new[] { at.x, at.y, at.z, turn.x, turn.y, turn.z, turn.w };
    }

    /// <summary>
    /// The game has made these again from a save. For the locker and the cardboard box, which never move in its own
    /// levels, it doesn't save where they were: it puts them where its own copy is, far away. So every piece goes back to
    /// where it stood, or, in a save from before that was written down, to where the map has it.
    /// </summary>
    public static void Back(List<(Thing Thing, string Name, GameObject Go)> those, Kept save, Transform root)
    {
        if (those.Count == 0) return;
        var kinds = Loaded(Kinds(), root);
        int back = 0, map = 0;
        foreach (var (t, name, go) in those)
            Util.Try("Furniture from the save", () =>
            {
                Block(go);
                var kind = Array.Find(kinds, k => k.Name.Equals(t.Text("name", "Crate"), StringComparison.OrdinalIgnoreCase));
                if (save.Places.TryGetValue(name, out var p))
                {
                    Move(go, new Vector3(p[0], p[1], p[2]), new Quaternion(p[3], p[4], p[5], p[6]));
                    back++;
                }
                else if (kind is not null && Util.Alive(kind.Source) && Lost(go, kind))
                {
                    var (at, turn) = Spot(t, kind);
                    Move(go, at, turn);
                    map++;
                }
            });
        Plugin.L.LogInfo($"Furniture from the save: {back} of {those.Count} back where it stood, {map} where the map has it.");
    }

    /// <summary>Is it where the game's own copy is? It may have fallen from there by now.</summary>
    private static bool Lost(GameObject go, Kind kind)
    {
        var off = go.transform.position - kind.Source.transform.position;
        return Math.Abs(off.x) < 0.5f && Math.Abs(off.z) < 0.5f;
    }

    private static void Move(GameObject go, Vector3 at, Quaternion turn)
    {
        go.transform.SetPositionAndRotation(at, turn);
        var body = go.GetComponent<Rigidbody>();
        if (!Util.Alive(body) || body.isKinematic) return;
        body.velocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
    }

    /// <summary>How the game's copy has to be turned to stand straight with its front forward, and the room it takes then, from where its own middle is.</summary>
    private static (Quaternion turn, Bounds box) Stand(Kind kind)
    {
        var t = kind.Source.transform;
        // Some lie a little askew, as somebody dropped them: to the nearest right angles.
        var lies = t.rotation;
        var forward = Straight(lies * Vector3.forward);
        var up = lies * Vector3.up;
        up = Straight(up - forward * Vector3.Dot(up, forward));
        var turn = Quaternion.Euler(0f, kind.Front, 0f) * Quaternion.LookRotation(forward, up);

        var back = Quaternion.Inverse(lies);
        var box = new Bounds();
        bool any = false;
        foreach (var c in kind.Source.GetComponentsInChildren<BoxCollider>(true))
        {
            if (c.isTrigger) continue;
            for (int i = 0; i < 8; i++)
            {
                var half = c.size * 0.5f;
                var corner = c.center + new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z);
                var p = turn * (back * (c.transform.TransformPoint(corner) - t.position));
                if (any) box.Encapsulate(p);
                else box = new Bounds(p, Vector3.zero);
                any = true;
            }
        }
        return (turn, box);
    }

    /// <summary>The one of the six main directions nearest to this one.</summary>
    private static Vector3 Straight(Vector3 v)
    {
        float x = Math.Abs(v.x), y = Math.Abs(v.y), z = Math.Abs(v.z);
        if (x >= y && x >= z) return new Vector3(Math.Sign(v.x), 0f, 0f);
        return y >= z ? new Vector3(0f, Math.Sign(v.y), 0f) : new Vector3(0f, 0f, Math.Sign(v.z));
    }

    /// <summary>Takes away what it does in the story, before it has started. It stays where it is, so it needn't be saved either.</summary>
    private static void Quiet(GameObject go, bool hack)
    {
        void Off<T>() where T : Component
        {
            foreach (var c in go.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(c);
        }
        Off<timebomb>();
        Off<QuestAction>();
        if (!hack)
        {
            Off<Hackable>();
            Off<Triggerer>(); // it opens the computer when she comes near
            Off<Interaction>();
            Off<frob>();
        }
        Off<SaveSystemComponent>();
        foreach (var body in go.GetComponentsInChildren<Rigidbody>(true)) body.isKinematic = true;
    }

    /// <summary>NPCs walk around it. Most of the game's furniture has this already.</summary>
    private static void Block(GameObject go)
    {
        if (Util.Alive(go.GetComponentInChildren<NavMeshObstacle>(true))) return;
        foreach (var c in go.GetComponentsInChildren<BoxCollider>(true))
        {
            if (c.isTrigger) continue;
            var o = c.gameObject.AddComponent<NavMeshObstacle>();
            o.shape = NavMeshObstacleShape.Box;
            o.center = c.center;
            o.size = c.size;
            o.carving = true;
            return; // an object can only have one
        }
    }
}
