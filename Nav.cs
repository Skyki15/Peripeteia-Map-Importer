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

    /// <summary>Takes the last map's ground away again: Unity keeps it, and NPCs of the next level would walk on it.</summary>
    public static void Clear()
    {
        foreach (var n in Ours) NavMesh.RemoveNavMeshData(n);
        Ours.Clear();
    }

    public static void Build(List<Mesh> walls, Bounds bounds)
    {
        NavMesh.RemoveAllNavMeshData();
        if (walls.Count == 0) return;

        var items = new Il2CppStructArray<NavMeshBuildSource>(walls.Count);
        for (int i = 0; i < walls.Count; i++)
            items[i] = new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Mesh,
                sourceObject = walls[i],
                transform = Matrix4x4.identity,
                size = Vector3.one,
                area = 0
            };
        var sources = ListOf(items);
        bounds.Expand(2f);

        int kinds = NavMesh.GetSettingsCount();
        var log = new List<string>();
        for (int i = 0; i < kinds; i++)
        {
            var w = Stopwatch.StartNew();
            var s = NavMesh.GetSettingsByIndex(i);
            try
            {
                var data = NavMeshBuilder.BuildNavMeshData(s, sources, bounds, Vector3.zero, Quaternion.identity);
                if (!Util.Alive(data)) { log.Add($"{s.agentRadius:0.##} m: nothing"); continue; }
                Ours.Add(NavMesh.AddNavMeshData(Made.Add(data)));
                log.Add($"{s.agentRadius:0.##} m wide, {s.agentHeight:0.##} m high in {w.ElapsedMilliseconds} ms");
            }
            catch (Exception e) { Util.Warn("walkable ground " + i, e); }
        }
        Plugin.L.LogInfo($"Walkable ground for {kinds} sizes of NPC: {string.Join("; ", log)}.");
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
