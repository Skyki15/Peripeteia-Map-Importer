using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>Places the player, NPCs and items.</summary>
internal static class Things
{
    // Her body is a capsule two metres high with its middle at her own position.
    private const float HalfHeight = 1.09f;

    /// <summary>Where the player starts, standing on the floor under it.</summary>
    public static (Vector3 at, float yaw) Start(Level level)
    {
        var t = level.Things.FirstOrDefault(x => x.Is("info_player_start") || x.Is("player"));
        if (t is null)
        {
            var b = level.Bounds;
            var at = NavMesh.SamplePosition(b.center, out var hit, b.extents.magnitude, NavMesh.AllAreas) ? hit.position : new Vector3(b.center.x, b.max.y, b.center.z);
            Plugin.L.LogWarning($"{level.Entry.Name}: no player start (info_player_start) in the map. She starts near its middle.");
            return (at + Vector3.up * HalfHeight, 0f);
        }
        return (Stand(t.At), t.Yaw);
    }

    /// <summary>Where her middle is if she stands on the floor under this point.</summary>
    public static Vector3 Stand(Vector3 p)
    {
        if (Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out RaycastHit floor, 4f, 1, QueryTriggerInteraction.Ignore))
            p.y = floor.point.y + HalfHeight;
        return p;
    }

    public static void Look(float yaw)
    {
        foreach (var cam in Object.FindObjectsOfType<CameraPivot>()) cam.forceRotation(new Vector3(0f, yaw, 0f));
    }

    public static void PutPlayer(Vector3 at, float yaw)
    {
        var pm = Object.FindObjectOfType<PlayerMovement>();
        if (!Util.Alive(pm))
        {
            Plugin.L.LogWarning("The player wasn't found, so she couldn't be put at the start.");
            return;
        }
        var body = pm.GetComponent<CharacterController>();
        bool on = Util.Alive(body) && body.enabled;
        if (on) body.enabled = false; // it would hold her where she is
        pm.transform.position = at;
        if (on) body.enabled = true;
        Physics.SyncTransforms();
        Look(yaw);
    }

    // ------------------------------------------------------------------ saving

    /// <summary>The NPCs and items of the map that are in the level, and what they are there (null: gone since).</summary>
    public static readonly List<(Thing Thing, GameObject Go)> Placed = new();

    /// <summary>Every NPC and item the map has, with its name in a save.</summary>
    public static Dictionary<Thing, string> Names(Level level) =>
        Kept.Names(level.Things.Where(t => t.Is("npc") || t.Is("item")), t => ($"{t.Class} {t.Text("name")}", t.At.x, t.At.y, t.At.z));

    /// <summary>Which of them the game has saved, and under which number.</summary>
    public static void Keep(Kept save, Level level)
    {
        var names = Names(level);
        foreach (var (t, go) in Placed)
        {
            if (!Util.Alive(go)) { save.Things[names[t]] = (Fate.Gone, 0); continue; }
            var ec = t.Is("npc") ? go.GetComponentInChildren<EnemyController>(true) : null;
            if (Util.Alive(ec) && ec.squadHatesPlayer && !Hostile(t)) save.Angry.Add(names[t]);
            var s = go.GetComponent<SaveSystemComponent>();
            save.Things[names[t]] = Util.Alive(s) ? (Fate.Saved, s.instanceID) : (Fate.Again, 0);
        }
    }

    /// <summary>
    /// The game has made the saved NPCs and items again. It doesn't know where they walk, and not that they're hostile:
    /// they get that back here. The hostile ones are handed back, as in <see cref="PutNpcs"/>.
    /// </summary>
    public static List<EnemyController> Restore(Level level, Transform root)
    {
        var hostile = new List<EnemyController>();
        if (Saves.Kept is not { } save) return hostile;
        var there = new Dictionary<int, GameObject>();
        foreach (var s in Object.FindObjectsOfType<SaveSystemComponent>(true)) there[s.instanceID] = s.gameObject;
        var again = new List<Thing>();
        int back = 0, walkers = 0, missing = 0;
        foreach (var (t, name) in Names(level))
        {
            if (!save.Things.TryGetValue(name, out var k)) continue;
            if (k.Fate == Fate.Again) { again.Add(t); continue; }
            var go = k.Fate == Fate.Saved && there.TryGetValue(k.Id, out var found) ? found : null;
            Placed.Add((t, go));
            if (go is null)
            {
                if (k.Fate == Fate.Saved) missing++;
                continue;
            }
            back++;
            if (!t.Is("npc")) continue;
            var ec = go.GetComponentInChildren<EnemyController>(true);
            if (!Util.Alive(ec)) continue;
            Util.Try("An NPC's walk", () =>
            {
                if (!Walk(level, t, ec, root)) return;
                walkers++;
                if (ec.NodeNumber >= ec.PatrolNodes.Length) ec.NodeNumber = 0;
            });
            if (Hostile(t) || save.Angry.Contains(name)) hostile.Add(ec);
            else if (go.GetComponentInChildren<HealthScript>(true) is not { dead: true }) Util.Try("An NPC's talk", () => Talks.Give(t, ec));
        }
        Plugin.L.LogInfo($"NPCs and items from the save: {back} are back, {missing} missing, {walkers} with a patrol, {hostile.Count} hostile, {again.Count} placed again.");
        if (again.Count > 0)
        {
            PutItems(level, again);
            hostile.AddRange(PutNpcs(level, again, root));
        }
        return hostile;
    }

    // ------------------------------------------------------------------ NPCs

    private sealed class Kind
    {
        public string Prefab, Name;
        public GameObject Source;
    }

    /// <summary>Every NPC the arena has loaded, ready to be copied, in the order of their names.</summary>
    private static List<Kind> Npcs()
    {
        var list = new List<Kind>();
        var seen = new HashSet<IntPtr>();
        foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<EnemyController>()))
        {
            var ec = obj?.TryCast<EnemyController>();
            if (!Util.Alive(ec)) continue;
            var root = ec.transform.root.gameObject;
            if (root.scene.IsValid() || !seen.Add(root.Pointer)) continue;
            list.Add(new Kind { Prefab = root.name.Trim(), Name = (ec.CharacterName ?? "").Trim(), Source = root });
        }
        return list.OrderBy(k => k.Prefab, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>NPCs and items with a name come when a button or trigger calls that name, all others are there from the start.</summary>
    public static List<Thing> AtOnce(Level level) => level.Things.Where(t => t.Text("targetname").Length == 0).ToList();

    /// <summary>Does the map have it attack her? One that talks doesn't, whatever else is set: the editors write "hostile" by themselves.</summary>
    private static bool Hostile(Thing npc) => npc.On("hostile", true) && !Talks.Wants(npc);

    /// <summary>Places the NPCs among these things. The hostile ones are handed back: they turn on her once they have started.</summary>
    public static List<EnemyController> PutNpcs(Level level, List<Thing> things, Transform root)
    {
        var hostile = new List<EnemyController>();
        var wanted = things.Where(t => t.Is("npc")).ToList();
        if (wanted.Count == 0) return hostile;
        var kinds = Npcs();
        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int put = 0, walkers = 0;
        foreach (var t in wanted)
        {
            // The editor shows these names where none was picked.
            string name = t.Text("name", "Basic Rifleman");
            var kind = Pick(kinds, name, k => k.Prefab, k => k.Name);
            if (kind is null) { unknown.Add(name.Length > 0 ? name : "(no name)"); continue; }
            // Its middle is marked in the map; the floor is up to a metre and a half below.
            if (!NavMesh.SamplePosition(t.At + Vector3.down * 0.9f, out var spot, 2.5f, NavMesh.AllAreas))
            {
                Plugin.L.LogWarning($"{level.Entry.Name}: the NPC '{name}' at {t.Where} has no floor to walk on, left out.");
                continue;
            }
            try
            {
                var go = Object.Instantiate(kind.Source.Cast<Object>(), spot.position, Quaternion.Euler(0f, t.Yaw, 0f))?.TryCast<GameObject>();
                if (!Util.Alive(go)) continue;
                var ec = go.GetComponentInChildren<EnemyController>(true);
                Placed.Add((t, go));
                // Set before it starts: without points of its own the game makes the place it stands on its only one.
                if (Util.Alive(ec) && Walk(level, t, ec, root)) walkers++;
                Util.Try("An NPC's talk", () => Talks.Give(t, ec));
                if (!go.activeSelf) go.SetActive(true);
                put++;
                if (Hostile(t) && Util.Alive(ec)) hostile.Add(ec);
            }
            catch (Exception e) { Util.Warn("npc " + name, e); }
        }
        Plugin.L.LogInfo($"NPCs: {put} of {wanted.Count} placed, {hostile.Count} of them hostile, {walkers} with a patrol.");
        if (unknown.Count > 0)
            Plugin.L.LogWarning($"{level.Entry.Name}: no NPC called {string.Join(", ", unknown)}. There are: {string.Join(", ", kinds.Select(k => k.Prefab))}.");
        return hostile;
    }

    /// <summary>Gives an NPC the points it walks to. False: it has none in the map.</summary>
    private static bool Walk(Level level, Thing t, EnemyController ec, Transform root)
    {
        var route = Route(level, t);
        if (route.Count == 0) return false;
        var nodes = new Il2CppReferenceArray<Transform>(route.Count);
        for (int i = 0; i < route.Count; i++)
        {
            var node = new GameObject($"patrol {ec.name} {i + 1}");
            node.transform.SetParent(root, false);
            node.transform.position = NavMesh.SamplePosition(route[i] + Vector3.down * 0.9f, out var on, 2.5f, NavMesh.AllAreas) ? on.position : route[i];
            nodes[i] = node.transform;
        }
        ec.PatrolNodes = nodes;
        return true;
    }

    /// <summary>
    /// The points an NPC walks to: its "target" names the first "patrol" point ("targetname"), whose own "target" names
    /// the next one, until there is none or the round is closed.
    /// </summary>
    public static List<Vector3> Route(Level level, Thing npc)
    {
        if (npc.Route is not null) return npc.Route;
        var route = new List<Vector3>();
        var used = new HashSet<Thing>();
        string next = npc.Text("target");
        while (next.Length > 0)
        {
            var point = level.Things.FirstOrDefault(t => (t.Is("patrol") || t.Is("path_corner")) && string.Equals(t.Text("targetname"), next, StringComparison.OrdinalIgnoreCase));
            if (point is null || !used.Add(point)) break;
            route.Add(point.At);
            next = point.Text("target");
        }
        return route;
    }

    /// <summary>By the object's own name first (there's only one of each), then by the name shown in the game.</summary>
    private static T Pick<T>(List<T> all, string name, Func<T, string> own, Func<T, string> shown) where T : class
    {
        name = Plain(name);
        if (name.Length == 0) return null;
        return all.Find(x => string.Equals(Plain(own(x)), name, StringComparison.Ordinal))
               ?? all.Find(x => string.Equals(Plain(own(x)), name, StringComparison.OrdinalIgnoreCase))
               ?? all.Find(x => string.Equals(Plain(shown(x)), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The names in the editor's list are written with plain letters ("7.62x39", not the multiplication sign).</summary>
    private static string Plain(string s) => (s ?? "").Trim().Replace('\u00d7', 'x').Replace('\u0141', 'L').Replace('"', '\'');

    // ------------------------------------------------------------------ items

    private sealed class Item
    {
        public string Prefab, Name;
        public GameObject Source;
    }

    public static void PutItems(Level level, List<Thing> things)
    {
        var wanted = things.Where(t => t.Is("item")).ToList();
        if (wanted.Count == 0) return;
        var all = new List<Item>();
        foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ItemInfo>()))
        {
            var ii = obj?.TryCast<ItemInfo>();
            if (!Util.Alive(ii)) continue;
            var go = ii.gameObject;
            // Prefabs only: not items lying in the level, not parts of something else.
            if (go.scene.IsValid() || ii.transform.parent != null) continue;
            all.Add(new Item { Prefab = go.name.Trim(), Name = (ii.ItemName ?? "").Trim(), Source = go });
        }
        all = all.OrderBy(i => i.Prefab, StringComparer.Ordinal).ToList();

        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int put = 0;
        foreach (var t in wanted)
        {
            string name = t.Text("name", "Medkit");
            var item = Pick(all, name, i => i.Prefab, i => i.Name);
            if (item is null) { unknown.Add(name.Length > 0 ? name : "(no name)"); continue; }
            try
            {
                var go = Object.Instantiate(item.Source.Cast<Object>(), t.At, Quaternion.Euler(0f, t.Yaw, 0f))?.TryCast<GameObject>();
                if (!Util.Alive(go)) continue;
                Placed.Add((t, go));
                if (!go.activeSelf) go.SetActive(true);
                put++;
            }
            catch (Exception e) { Util.Warn("item " + name, e); }
        }
        Plugin.L.LogInfo($"Items: {put} of {wanted.Count} placed.");
        if (unknown.Count > 0) Plugin.L.LogWarning($"{level.Entry.Name}: no item called {string.Join(", ", unknown)}.");
    }
}
