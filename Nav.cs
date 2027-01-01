using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;

namespace MapImporter;

/// <summary>
/// Works out where NPCs can walk. Unity can do that while the game runs, from meshes: once for every size of NPC the
/// game knows (its people, and the big ones like the tank).
/// </summary>
internal static class Nav
{
    private static readonly List<NavMeshDataInstance> Ours = new();

    // Big maps: the ground around her, one for every size of NPC, brought up to date in the background one by one.
    private static readonly List<(NavMeshBuildSettings kind, NavMeshData data)> Around = new();
    private static AsyncOperation _running;
    private static Il2CppSystem.Collections.Generic.List<NavMeshBuildSource> _from;
    private static Bounds _within;
    private static int _next;

    /// <summary>The ground is being worked out in the background: its meshes have to stay.</summary>
    public static bool Busy => _from is not null;

    /// <summary>How often the ground was worked out in the background, and how long the slowest time took. For the log.</summary>
    public static int Runs { get; private set; }
    public static float Longest { get; private set; }
    private static float _began;

    // People, and which others the map has. The game looks up places and ways without saying for which size: Unity takes the
    // nearest ground of any, and someone who starts on the tank's gets no way and stands still. So there's no ground of
    // sizes nobody has.
    private const int People = 0;
    private static HashSet<int> _sizes = new() { People };

    /// <summary>Which sizes of NPC the map has, besides people. Before Build and Follow.</summary>
    public static void For(IEnumerable<int> sizes) => _sizes = new HashSet<int>(sizes) { People };

    /// <summary>The sizes to work the ground out for, people first: where two lie equally near, the first counts.</summary>
    private static List<NavMeshBuildSettings> Sizes()
    {
        var list = new List<NavMeshBuildSettings>();
        float cell = 0f;
        for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
        {
            var s = NavMesh.GetSettingsByIndex(i);
            if (!_sizes.Contains(s.agentTypeID)) continue;
            if (s.agentTypeID == People) { cell = s.agentRadius / 3f; list.Insert(0, s); }
            else list.Add(s);
        }
        // Unity works the ground of big ones out in cells of metres, and it lies up to half a metre above the floor then:
        // in the same small cells as for people it lies where theirs does.
        for (int i = 0; i < list.Count && cell > 0f; i++)
        {
            var s = list[i];
            if (s.agentTypeID == People) continue;
            s.m_OverrideVoxelSize = 1;
            s.m_VoxelSize = cell;
            list[i] = s;
        }
        return list;
    }

    // Unity would use every core for it, and the picture had to wait for its turn.
    private const int Cores = 2;

    /// <summary>Takes the last map's ground away again: Unity keeps it, and NPCs of the next level would walk on it.</summary>
    public static void Clear()
    {
        if (Busy)
            foreach (var (_, data) in Around) NavMeshBuilder.Cancel(data);
        foreach (var n in Ours) NavMesh.RemoveNavMeshData(n);
        Ours.Clear();
        Around.Clear();
        Runs = 0;
        Longest = 0f;
        _running = null;
        _from = null;
    }

    /// <summary>From the map's solid meshes, each with where it stands.</summary>
    public static void Build(List<(Mesh, Matrix4x4)> walls, Bounds bounds)
    {
        NavMesh.RemoveAllNavMeshData();
        if (walls.Count == 0) return;

        var sources = Sources(walls);
        bounds.Expand(2f);
        var sizes = Sizes();
        var log = new List<string>();
        foreach (var s in sizes)
        {
            var w = Stopwatch.StartNew();
            try
            {
                var data = NavMeshBuilder.BuildNavMeshData(s, sources, bounds, Vector3.zero, Quaternion.identity);
                if (!Util.Alive(data)) { log.Add($"{s.agentRadius:0.##} m: nothing"); continue; }
                Ours.Add(NavMesh.AddNavMeshData(Made.Add(data)));
                log.Add($"{s.agentRadius:0.##} m wide, {s.agentHeight:0.##} m high in {w.ElapsedMilliseconds} ms");
            }
            catch (Exception e) { Util.Warn("walkable ground " + s.agentTypeID, e); }
        }
        Plugin.L.LogInfo($"Walkable ground for {sizes.Count} {(sizes.Count == 1 ? "size" : "sizes")} of NPC: {string.Join("; ", log)}.");
    }

    /// <summary>
    /// Works the ground of a big map out again, from the meshes there are now: at once (behind the loading screen), or in
    /// the background, where <see cref="Step"/> goes on with it. What hasn't changed isn't worked out again.
    /// </summary>
    public static void Follow(List<Mesh> walls, Bounds bounds, bool atOnce)
    {
        if (walls.Count == 0) return;
        if (Around.Count == 0)
        {
            NavMesh.RemoveAllNavMeshData();
            foreach (var kind in Sizes())
            {
                var data = Made.Add(new NavMeshData(kind.agentTypeID));
                Ours.Add(NavMesh.AddNavMeshData(data));
                Around.Add((kind, data));
            }
        }
        bounds.Expand(2f);
        var sources = Sources(walls.ConvertAll(w => (w, Matrix4x4.identity)));
        if (atOnce)
        {
            foreach (var (kind, data) in Around) NavMeshBuilder.UpdateNavMeshData(data, kind, sources, bounds);
            return;
        }
        _from = sources;
        _within = bounds;
        _next = 0;
        _running = null;
        _began = Time.unscaledTime;
    }

    public static void Step()
    {
        if (_from is null || _running is not null && !_running.isDone) return;
        if (_next >= Around.Count)
        {
            _from = null;
            _running = null;
            Runs++;
            Longest = Math.Max(Longest, Time.unscaledTime - _began);
            return;
        }
        var (kind, data) = Around[_next++];
        kind.m_MaxJobWorkers = Cores;
        _running = NavMeshBuilder.UpdateNavMeshDataAsync(data, kind, _from, _within);
    }

    private static Il2CppSystem.Collections.Generic.List<NavMeshBuildSource> Sources(List<(Mesh mesh, Matrix4x4 at)> walls)
    {
        var items = new Il2CppStructArray<NavMeshBuildSource>(walls.Count);
        for (int i = 0; i < walls.Count; i++)
            items[i] = new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Mesh,
                sourceObject = walls[i].mesh,
                transform = walls[i].at,
                size = Vector3.one,
                area = 0
            };
        return ListOf(items);
    }

    /// <summary>
    /// The game's own kind of list around an array. Made by hand: the list's own Add isn't in the game for this type.
    /// </summary>
    private static Il2CppSystem.Collections.Generic.List<NavMeshBuildSource> ListOf(Il2CppStructArray<NavMeshBuildSource> items)
    {
        var type = Il2CppClassPointerStore<Il2CppSystem.Collections.Generic.List<NavMeshBuildSource>>.NativeClassPtr;
        IL2CPP.il2cpp_runtime_class_init(type);
        var list = new Il2CppSystem.Collections.Generic.List<NavMeshBuildSource>(IL2CPP.il2cpp_object_new(type));
        list._items = items;
        list._size = items.Length;
        return list;
    }
}
