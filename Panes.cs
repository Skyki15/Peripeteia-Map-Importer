using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// The map's windows. Shots, blades, explosions and she herself break them by the game's own script for that, which also
/// leaves the holes in them; its layer for glass is what enemies look through. The shards are those of its bottles, as
/// the ones of its windows aren't loaded here.
/// </summary>
internal static class Panes
{
    private sealed class Pane
    {
        public Vector3 At;
        public Quaternion Turn;
        public float Size;
        public List<Wall> Walls;
        public Mesh Body;
        /// <summary>How many hits it takes (0: it never breaks), and how many it still takes.</summary>
        public int Hits, Left;
        public string Target = "";

        public GameObject Go;
        public damageScript Is;
        public string Where => new Thing { At = At }.Where;
    }

    private static readonly List<Pane> Whole = new(); // those that can still break
    private static readonly Dictionary<string, int> Kept = new(); // all that are hurt or broken: what's left of them
    private static Dictionary<Pane, string> _names = new();
    private static int _layer, _through;
    private static Material _splinter;

    public static void Clear()
    {
        Whole.Clear();
        Kept.Clear();
        _names = new();
        _splinter = null;
    }

    public static void Build(Level level, Transform root)
    {
        var all = level.Parts.Where(p => p.IsGlass && p.Walls.Count > 0).Select(p => new Pane
        {
            At = p.Thing.At, Turn = Quaternion.identity, Size = 1f, Walls = p.Walls, Body = p.Body,
            Hits = p.Hits, Target = p.Thing.Text("target")
        }).Concat(level.Walls.Where(w => w.Hits is not null).Select(w => new Pane
        {
            At = w.At, Turn = w.Turn, Size = w.Size, Walls = new() { w }, Body = w.Mesh, Hits = w.Hits ?? 0
        })).ToList();
        if (all.Count == 0) return;

        _layer = LayerMask.NameToLayer("Glass");
        _through = LayerMask.NameToLayer("Ignore Raycast");
        _names = MapImporter.Kept.Names(all, p => ("glass", p.At.x, p.At.y, p.At.z));
        // In the pane's own, something this small could hardly be seen.
        _splinter = (level.Looks ?? new Looks(_ => null)).Glass("glass splinters", null, new Color(0.82f, 0.9f, 0.88f, 1f), 0.6f);
        var marks = Marks();
        var shards = Shards();
        int gone = 0;
        foreach (var p in all)
        {
            p.Left = p.Hits;
            if (p.Hits > 0 && Saves.Kept is { } save && save.Panes.TryGetValue(_names[p], out int left))
            {
                p.Left = Math.Clamp(left, 0, p.Hits);
                if (p.Left < p.Hits) Kept[_names[p]] = p.Left;
                if (p.Left == 0) { gone++; continue; }
            }
            Util.Try($"The window at {p.Where}", () => Put(p, root, marks, shards));
        }
        Plugin.L.LogInfo($"Windows: {all.Count(p => p.Hits > 0)} that can break, {all.Count(p => p.Hits == 0)} that can't, {gone} broken in the save. "
                         + $"Holes: {(marks is null ? "none" : string.Join(", ", marks.Select(m => m.name)))}; shards: {(Util.Alive(shards) ? shards.name : "none")}.");
    }

    private static void Put(Pane p, Transform root, Il2CppReferenceArray<GameObject> marks, GameObject shards)
    {
        var go = p.Go = new GameObject("Window") { layer = _layer };
        go.transform.SetParent(root, false);
        go.transform.SetPositionAndRotation(p.At, p.Turn);
        go.transform.localScale = Vector3.one * p.Size;
        // The game's script wants the biggest picture on the thing itself.
        bool first = true;
        foreach (var w in p.Walls.Where(w => (w.Surface & Surface.Seen) != 0).OrderByDescending(w => w.Mesh.bounds.size.sqrMagnitude))
        {
            var seen = go;
            if (!first)
            {
                seen = new GameObject(w.Name) { layer = _layer };
                seen.transform.SetParent(go.transform, false);
            }
            first = false;
            seen.AddComponent<MeshFilter>().sharedMesh = w.Mesh;
            var r = seen.AddComponent<MeshRenderer>();
            r.sharedMaterial = w.Material;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.shadowCastingMode = ShadowCastingMode.Off; // the sun comes in
        }
        go.AddComponent<MeshCollider>().sharedMesh = p.Body;
        if (p.Hits == 0)
        {
            go.AddComponent<FootstepEmitter>().assignedSound = Stuff.Glass;
            return;
        }

        var d = p.Is = go.AddComponent<damageScript>();
        d.hitPoints = p.Left;
        d.AlwaysOneDamage = true;
        d.penetrable = true; // bullets go on behind it
        d.seeThrough = true;
        d.collisionsCanDamage = true; // things thrown at it
        d.HitPrefab = marks ?? new Il2CppReferenceArray<GameObject>(0);
        d.DestructionPrefab = shards;
        d.particleSizeMultiplier = 2f;
        d.particleCountMultiplier = 1f;
        d.Triggers ??= new(0);

        // Nobody walks through it, until it's broken.
        var b = p.Body.bounds;
        var block = go.AddComponent<NavMeshObstacle>();
        block.shape = NavMeshObstacleShape.Box;
        block.center = b.center;
        block.size = b.size;
        block.carving = true;
        block.carveOnlyStationary = true;
        Whole.Add(p);
    }

    /// <summary>What the game leaves where a shot hits glass: a hole, and splinters that can be heard.</summary>
    private static Il2CppReferenceArray<GameObject> Marks()
    {
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<hitPrefab>()))
        {
            var all = o?.TryCast<hitPrefab>()?.hitPrefabs;
            if (all is { Length: > 0 } && all.All(g => Util.Alive(g) && g.name.Contains("Glass"))) return all;
        }
        return null;
    }

    private static GameObject Shards()
    {
        GameObject best = null;
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<damageScript>()))
        {
            var d = o?.TryCast<damageScript>();
            if (!Util.Alive(d) || !Util.Alive(d.BreakSound) || d.BreakSound.name != "glassBreak" || !Util.Alive(d.DestructionPrefab)) continue;
            best = d.DestructionPrefab;
            if (d.name == "Bottle") break;
        }
        return best;
    }

    public static void Tick()
    {
        // What one sets off could bring in something that breaks another.
        for (int i = Whole.Count - 1; i >= 0; i--)
        {
            var p = Whole[i];
            bool there = Util.Alive(p.Go);
            if (there && p.Go.activeSelf)
            {
                if (!p.Is.started) continue;
                int left = p.Is.CurrentHitPoints;
                if (left == p.Left) continue;
                p.Left = left;
                Kept[_names[p]] = left;
                // After an explosion the game forgets to make it solid for shots again.
                if (p.Go.layer == _through) p.Is.setBaseLayer();
                continue;
            }
            Whole.RemoveAt(i);
            p.Left = 0;
            Kept[_names[p]] = 0;
            Plugin.L.LogInfo($"The window at {p.Where} is broken.");
            if (there) Util.Try("The shards of a window", () => Fall(p));
            Sounds.Play(p.At, 1f, "shards", "glassBreak");
            if (p.Target.Length > 0) Util.Try("What a window sets off", () => Parts.SetOff(p.Target));
        }
    }

    /// <summary>The game has let go of the shards, but those of a bottle only start when they are switched on.</summary>
    private static void Fall(Pane p)
    {
        var go = p.Is.DestructionGO;
        if (!Util.Alive(go)) return;
        go.layer = 0;
        var s = p.Body.bounds.size * p.Size;
        var look = go.GetComponent<ParticleSystemRenderer>();
        if (Util.Alive(look) && Util.Alive(_splinter)) look.sharedMaterial = _splinter;
        go.SetActive(true);
        var all = go.GetComponent<ParticleSystem>();
        if (Util.Alive(all)) all.Emit(Math.Clamp((int)((s.x * s.y + s.y * s.z + s.z * s.x) * 40f), 12, 150));
        Object.Destroy(go, 12f);
    }

    public static void Keep(Kept save)
    {
        foreach (var (name, left) in Kept) save.Panes[name] = left;
    }
}
