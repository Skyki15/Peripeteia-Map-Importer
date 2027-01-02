using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>Places the player, NPCs and items (furniture: see <see cref="Furniture"/>).</summary>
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
        if (Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out RaycastHit floor, 4f, Util.Ground, QueryTriggerInteraction.Ignore))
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

    /// <summary>The NPCs, items and furniture of the map that are in the level, and what they are there (null: gone since).</summary>
    public static readonly List<(Thing Thing, GameObject Go)> Placed = new();

    public static void Clear()
    {
        Placed.Clear();
        Walkers.Clear();
        Kinds.Clear();
        _items = null;
    }

    /// <summary>Every NPC, item and piece of furniture the map has, with its name in a save.</summary>
    public static Dictionary<Thing, string> Names(Level level) =>
        Kept.Names(level.Things.Where(t => t.Comes), t => ($"{t.Class} {t.Text("name")}", t.At.x, t.At.y, t.At.z));

    /// <summary>This NPC is dead, or gone altogether.</summary>
    public static bool Dead(GameObject npc) => !Util.Alive(npc) || npc.GetComponentInChildren<HealthScript>(true) is { dead: true };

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
            if (Util.Alive(s) && t.Is("furniture")) save.Places[names[t]] = Furniture.Place(go);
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
        var pieces = new List<(Thing, string, GameObject)>();
        int back = 0, walkers = 0, missing = 0;
        foreach (var (t, name) in Names(level))
        {
            if (!save.Things.TryGetValue(name, out var k))
            {
                if (t.Is("note") && t.Text("targetname").Length == 0) again.Add(t); // the map has got it since
                continue;
            }
            var go = k.Fate == Fate.Saved && there.TryGetValue(k.Id, out var found) ? found : null;
            // Furniture the game hasn't brought back stands where the map has it.
            if (k.Fate == Fate.Again || go is null && k.Fate == Fate.Saved && t.Is("furniture")) { again.Add(t); continue; }
            Placed.Add((t, go));
            if (go is null)
            {
                if (k.Fate == Fate.Saved) missing++;
                continue;
            }
            back++;
            if (t.Is("furniture")) pieces.Add((t, name, go));
            if (!t.Is("npc")) continue;
            var ec = go.GetComponentInChildren<EnemyController>(true);
            if (!Util.Alive(ec)) continue;
            Util.Try("An NPC's weapon", () => Weapons.Back(t, ec));
            if (!Dead(go)) Util.Try("An NPC's squad", () => Squads.Join(t, go, ec));
            Util.Try("An NPC's walk", () =>
            {
                if (!Walk(level, t, ec, root)) return;
                walkers++;
                if (ec.NodeNumber >= ec.PatrolNodes.Length) ec.NodeNumber = 0;
            });
            if (Hostile(t) || save.Angry.Contains(name)) hostile.Add(ec);
            else if (go.GetComponentInChildren<HealthScript>(true) is not { dead: true }) Util.Try("An NPC's talk", () => Talks.Give(t, ec));
        }
        Plugin.L.LogInfo($"NPCs, items and furniture from the save: {back} are back, {missing} missing, {walkers} with a patrol, {hostile.Count} hostile, {again.Count} placed again.");
        Furniture.Back(pieces, save, root);
        if (again.Count > 0)
        {
            Furniture.Put(level, again, root);
            Papers.Put(level, again, root);
            PutItems(level, again);
            hostile.AddRange(PutNpcs(level, again, root));
        }
        Util.Try("The containers", () => Boxes.Restore(there));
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

    /// <summary>The sizes of the map's NPCs, as Unity numbers them: people, tanks...</summary>
    public static List<int> Sizes(Level level)
    {
        var kinds = Npcs();
        var sizes = new List<int>();
        foreach (var name in level.Things.Where(t => t.Is("npc")).Select(t => t.Text("name", "Basic Rifleman")).Distinct())
            if (Pick(kinds, name, k => k.Prefab, k => k.Name)?.Source.GetComponentInChildren<NavMeshAgent>(true) is { } agent) sizes.Add(agent.agentTypeID);
        return sizes;
    }

    /// <summary>
    /// NPCs, items and furniture with a name come when a button or trigger calls that name, all others are there from the
    /// start. So are NPCs whose name nothing calls: they have it for an action or a song.
    /// </summary>
    public static List<Thing> AtOnce(Level level) =>
        level.Things.Where(t => t.Text("targetname") is var name && (name.Length == 0 || t.Is("npc") && !Journal.IsCalled(name))).ToList();

    /// <summary>Does the map have it attack her? One that talks doesn't, whatever else is set: the editors write "hostile" by themselves.</summary>
    public static bool Hostile(Thing npc) => npc.On("hostile", true) && !Talks.Wants(npc);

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
                Util.Try("An NPC's squad", () => Squads.Join(t, go, ec));
                Util.Try("An NPC's talk", () => Talks.Give(t, ec));
                Util.Try("An NPC's weapon", () => Weapons.Give(level.Entry.Name, t, ec));
                Util.Try("What an NPC carries", () => Boxes.Pockets(t, ec));
                Util.Try("What an NPC sells", () => Boxes.Come(t, go));
                if (!go.activeSelf) go.SetActive(true);
                put++;
                if ((Hostile(t) || Squads.Angry(t)) && Util.Alive(ec)) hostile.Add(ec);
            }
            catch (Exception e) { Util.Warn("npc " + name, e); }
        }
        Plugin.L.LogInfo($"NPCs: {put} of {wanted.Count} placed, {hostile.Count} of them hostile, {walkers} with a patrol.");
        Squads.Tell(level.Entry.Name, wanted);
        if (unknown.Count > 0)
            Plugin.L.LogWarning($"{level.Entry.Name}: no NPC called {string.Join(", ", unknown)}. There are: {string.Join(", ", kinds.Select(k => k.Prefab))}.");
        return hostile;
    }

    /// <summary>
    /// Puts an NPC somewhere else for good. Without a patrol the place it stands on is its home, where it goes back to and
    /// which way it looks there, so that moves along; with one it walks on from there. False: there's no floor.
    /// </summary>
    public static bool Move(Level level, Thing t, GameObject go, Thing to)
    {
        var ec = go.GetComponentInChildren<EnemyController>(true);
        if (!Util.Alive(ec)) return false;
        if (!NavMesh.SamplePosition(to.At + Vector3.down * 0.9f, out var spot, 2.5f, NavMesh.AllAreas))
        {
            Plugin.L.LogWarning($"{level.Entry.Name}: '{to.Text("targetname")}' at {to.Where} has no floor an NPC can stand on.");
            return false;
        }
        var agent = ec.agent;
        var turn = Quaternion.Euler(0f, to.Yaw, 0f);
        var middle = spot.position + Vector3.up * (Util.Alive(agent) ? agent.baseOffset : 0.92f);
        if (!Util.Alive(agent) || !agent.isActiveAndEnabled || !agent.Warp(middle)) ec.transform.position = middle;
        ec.transform.rotation = turn;
        ec.goToPosition = spot.position;
        ec.standingLookPosition = middle + turn * Vector3.forward * 5f;
        if (Route(level, t).Count < 2 && ec.PatrolNodes is { Length: 1 } home && Util.Alive(home[0]))
        {
            home[0].position = spot.position;
            home[0].rotation = turn;
        }
        Physics.SyncTransforms();
        return true;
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
        if (route.Count > 1) Walkers.Add(new Walker { Npc = ec });
        Util.Try("Looking at an NPC's way", () => CanWalk(level, t, ec, nodes));
        return true;
    }

    /// <summary>Says in the log if an NPC can't get from one of its points to the next.</summary>
    private static void CanWalk(Level level, Thing t, EnemyController ec, Il2CppReferenceArray<Transform> nodes)
    {
        // The ground is asked for as people walk it, not for the big ones like the tank.
        if (nodes.Length < 2 || ec.GetComponentInChildren<NavMeshAgent>(true) is not { agentTypeID: 0 }) return;
        var way = new NavMeshPath();
        for (int i = 0; i < nodes.Length; i++)
        {
            int to = (i + 1) % nodes.Length;
            NavMesh.CalculatePath(nodes[i].position, nodes[to].position, NavMesh.AllAreas, way);
            if (way.status != NavMeshPathStatus.PathComplete)
                Plugin.L.LogWarning($"{level.Entry.Name}: '{t.Text("name")}' at {t.Where} can't walk from its patrol point {i + 1} to {to + 1}. Ways and stairs have to be about 1.5 m wide.");
        }
    }

    private sealed class Walker
    {
        public EnemyController Npc;
        public float Since;  // it has been waiting since then, 0: it's on its way
        public int Tries;    // how often it was shown the way to this point
        public bool Told;    // the log knows about it
    }

    private static readonly List<Walker> Walkers = new();
    private static float _look;

    /// <summary>
    /// Sends NPCs on that would wait forever. The game counts a point as reached only for someone who was at least a metre
    /// away from it before, so an NPC that stands on its first point from the start never sets off. And one that the game
    /// found no way for stands still, too.
    /// </summary>
    public static void Tick()
    {
        float now = Time.time;
        if (Walkers.Count == 0 || now < _look) return;
        _look = now + 0.25f;
        for (int i = Walkers.Count - 1; i >= 0; i--)
        {
            var w = Walkers[i];
            if (!Util.Alive(w.Npc)) { Walkers.RemoveAt(i); continue; }
            // A moment's wait: right after setting off, the distance is still the one of the way before.
            if (w.Npc.status != EnemyController.AIStatus.patrolling || w.Npc.nextWaypoint) { w.Since = 0f; w.Tries = 0; }
            else if (w.Since == 0f) w.Since = now;
            else if (now - w.Since > 1f)
            {
                w.Since = 0f;
                if (!Util.Try("Sending an NPC on", () => SendOn(w))) Walkers.RemoveAt(i);
            }
        }
    }

    private static void SendOn(Walker w)
    {
        var npc = w.Npc;
        var nodes = npc.PatrolNodes;
        if (nodes is null || npc.NodeNumber >= nodes.Length || !Util.Alive(nodes[npc.NodeNumber])) return;
        var agent = npc.agent;
        var feet = npc.transform.position + Vector3.down * (Util.Alive(agent) ? agent.baseOffset : 0.92f);
        var way = nodes[npc.NodeNumber].position - feet;
        bool there = way.magnitude < 1.5f;
        if (!w.Told)
        {
            w.Told = true;
            string ground = NavMesh.SamplePosition(npc.transform.position, out var near, 15f, 1)
                ? $"{new Vector2(near.position.x - feet.x, near.position.z - feet.z).magnitude:0.00} m aside and {near.position.y - feet.y:0.00} m above its feet" : "nowhere";
            string agents = Util.Alive(agent) ? $"on the ground {agent.isOnNavMesh}, size {agent.agentTypeID}, speed {agent.speed:0.0}" : "no agent";
            Plugin.L.LogInfo($"'{npc.name}' waits at its patrol point {npc.NodeNumber + 1}, {way.magnitude:0.0} m from it: {(there ? "sent on to the next" : "shown the way")}. "
                             + $"(The game finds the ground {ground}; {agents}; its last way: {(npc.AIPath is { } p ? p.status.ToString() : "none")}.)");
        }
        if (there || !Util.Alive(agent) || !agent.isActiveAndEnabled || !agent.isOnNavMesh || w.Tries >= 2)
        {
            npc.nextWaypoint = true;
            w.Tries = 0;
            return;
        }
        // Asked of the NPC itself, Unity looks for a way for its own size. The game asks again only when someone stands still.
        w.Tries++;
        npc.standingTimer = 0f;
        agent.SetDestination(nodes[npc.NodeNumber].position);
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

    /// <summary>Every item the arena has loaded, in the order of their names.</summary>
    private static List<Item> Items()
    {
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
        return all.OrderBy(i => i.Prefab, StringComparer.Ordinal).ToList();
    }

    /// <summary>The item of this name: the name of its object in the game, and the one she sees. Null: there is none.</summary>
    public static (string Prefab, string Name)? ItemNamed(string name) =>
        Pick(Items(), name, i => i.Prefab, i => i.Name) is { } item ? (item.Prefab, item.Name.Length > 0 ? item.Name : item.Prefab) : null;

    private static readonly Dictionary<string, GameObject> Kinds = new(StringComparer.OrdinalIgnoreCase);
    private static List<Item> _items;

    /// <summary>What the game copies to make an item of this name. Null: there is none.</summary>
    public static GameObject ItemOf(string name)
    {
        // Containers ask for many names at once, and looking through everything the game has loaded takes its time.
        if (!Kinds.TryGetValue(name, out var go)) Kinds[name] = go = Pick(_items ??= Items(), name, i => i.Prefab, i => i.Name)?.Source;
        return go;
    }

    public static void PutItems(Level level, List<Thing> things)
    {
        var wanted = things.Where(t => t.Is("item")).ToList();
        if (wanted.Count == 0) return;
        var all = Items();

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
