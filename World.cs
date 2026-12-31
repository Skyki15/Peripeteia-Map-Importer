using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>A piece of the map as the game needs it.</summary>
internal sealed class Wall
{
    public string Name;
    public Mesh Mesh;
    public Material Material;
    public Surface Surface;
}

/// <summary>Everything read from a map file.</summary>
internal sealed class Level
{
    public MapEntry Entry;
    public Thing World = new() { Class = "worldspawn" };
    public readonly List<Wall> Walls = new();
    public readonly List<Thing> Things = new();
    public readonly List<Part> Parts = new();
    public Bounds Bounds;
}

/// <summary>
/// Puts a map into the arena's level: everything of the arena is switched off except the player, her interface and the
/// game's own workings, and the map takes its place. It happens behind the loading screen, before anything has started.
/// </summary>
internal static class World
{
    /// <summary>Map units in a metre: Marie, two metres high, is 64 units.</summary>
    public const double UnitsPerMetre = 32;

    /// <summary>What TrenchBroom writes for a block drawn before a texture was picked.</summary>
    private const string NoTexture = "__TB_empty";

    // The arena's top objects that stay: the player and the game itself, and the sky that lights what is in shadow.
    private static readonly string[] Stay = { "GameObjects", "StaticLightingSky" };

    public static bool Build(Scene scene, MapEntry entry)
    {
        var watch = Stopwatch.StartNew();
        Level level;
        BigMap big = null;
        try
        {
            if (entry.IsBig) (big, level) = BigMap.Read(entry);
            else level = entry.IsModel ? ModelMap.Read(entry) : Read(entry);
        }
        catch (Exception e)
        {
            Plugin.L.LogError($"The map '{entry.Name}' can't be read: {(e is MapException ? e.Message : e.ToString())}. You are in the normal arena.");
            return false;
        }

        var root = new GameObject("Custom map");
        SceneManager.MoveGameObjectToScene(root, scene);
        int off = 0;
        foreach (var go in scene.GetRootGameObjects())
        {
            if (!Util.Alive(go) || go.Pointer == root.Pointer || Stay.Contains(go.name)) continue;
            if (!go.activeSelf) continue;
            go.SetActive(false);
            off++;
            // What lies around in the arena isn't part of the map, so it doesn't belong into a save of it either.
            foreach (var s in go.GetComponentsInChildren<SaveSystemComponent>(true)) Object.DestroyImmediate(s);
        }

        Util.Try("The surfaces", () => Surfaces.Note(level.Walls.Concat(level.Parts.SelectMany(p => p.Walls))));
        Util.Try("The marks in the ground", () => Marks.Note(level.Walls.Concat(level.Parts.SelectMany(p => p.Walls))));

        // The arena's baked light would colour her and the NPCs as if they stood in the arena.
        Util.Try("Switching off the arena's baked light", () => LightmapSettings.lightProbes = null);

        int solid = 0, triangles = 0;
        bool any = false;
        foreach (var w in level.Walls)
        {
            Put(w, root.transform);
            if ((w.Surface & Surface.Solid) != 0) solid++;
            triangles += w.Mesh.triangles.Length / 3;
            if (any) level.Bounds.Encapsulate(w.Mesh.bounds);
            else level.Bounds = w.Mesh.bounds;
            any = true;
        }
        if (big is not null) big.Put(root.transform, Saves.Kept?.At is { } at ? new Vector3(at[0], at[1], at[2]) : level.Things[0].At);
        Physics.SyncTransforms();
        long walls = watch.ElapsedMilliseconds;

        Util.Try("The light", () => Lights.Build(level, root.transform));
        Util.Try("The rain", Rain.Prepare);
        if (big is null) Util.Try("The walkable ground", () => Nav.Build(level.Walls.Where(w => (w.Surface & Surface.Solid) != 0).Select(w => w.Mesh).ToList(), level.Bounds));
        var runner = root.AddComponent<Runner>();
        runner.Begin(level);
        Util.Try("The talks", () => Talks.Read(level));
        Util.Try("Doors, ladders, water and triggers", () => Parts.Build(level, root.transform, runner.Arrive));

        Plugin.L.LogInfo($"Map '{entry.Name}': {level.Walls.Count} pieces ({solid} solid), {triangles} triangles, {level.Bounds.size.x:0} x {level.Bounds.size.z:0} m and {level.Bounds.size.y:0} m high, "
                         + $"{level.Things.Count} things placed; {off} objects of the arena switched off; {walls} ms for the walls, {watch.ElapsedMilliseconds} ms in all.");
        return true;
    }

    /// <summary>What may be placed in a map as a point, walls aside.</summary>
    private static readonly string[] Known = { "info_player_start", "player", "npc", "patrol", "path_corner", "item", "light", "light_sun", "info_teleport_destination", "talk" };

    /// <summary>Reads a .map or .vmf file: its walls as meshes, and what is placed in it.</summary>
    private static Level Read(MapEntry entry)
    {
        var map = MapFile.Load(entry.Path);
        var level = new Level { Entry = entry };
        var looks = new Looks(Maps.Textures(entry));
        var pieces = Mesher.Build(map, UnitsPerMetre, looks.Size, out int brushes);
        string file = System.IO.Path.GetFileName(entry.Path);
        foreach (var w in map.Warnings) Plugin.L.LogWarning($"{file}, {w}.");
        foreach (var w in map.Notes) Plugin.L.LogInfo($"{file}: {w}.");
        if (pieces.Count == 0) throw new MapException("there are no walls in it");

        int n = 0;
        foreach (var p in pieces)
        {
            bool seen = (p.Surface & Surface.Seen) != 0;
            string name = seen ? p.Texture : "invisible";
            level.Walls.Add(new Wall
            {
                Name = $"{name} {++n}",
                Mesh = MeshOf(name, p.Points, p.Normals, p.Tangents, p.Uvs, p.Triangles),
                Material = seen ? looks.Material(p.Texture) : null,
                Surface = p.Surface
            });
        }
        int warned = map.Warnings.Count;
        foreach (var e in map.Entities)
        {
            if (e.Class.Equals("worldspawn", StringComparison.OrdinalIgnoreCase)) level.World = Thing.From(e, UnitsPerMetre);
            else if (e.Brushes.Count == 0) level.Things.Add(Thing.From(e, UnitsPerMetre));
            else if (Mesher.IsPart(e.Class) && PartOf(e, map, looks) is { } part) level.Parts.Add(part);
        }
        foreach (var w in map.Warnings.Skip(warned)) Plugin.L.LogWarning($"{file}, {w}.");
        if (looks.Missing.Remove(NoTexture))
            Plugin.L.LogInfo($"{file}: some blocks have no texture yet, shown as purple checks. Pick one for them in the editor.");
        if (looks.Missing.Count > 0)
            Plugin.L.LogWarning($"{file}: {looks.Missing.Count} texture(s) not found, shown as purple checks: {string.Join(", ", looks.Missing)}. They belong into {System.IO.Path.Combine(Maps.Folder, "textures")} as PNG or JPG.");
        var strange = level.Things.Where(t => !Known.Contains(t.Class.ToLowerInvariant())).GroupBy(t => t.Class).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Count()} {g.Key}").ToList();
        if (strange.Count > 0) Plugin.L.LogInfo($"{file}: left out, as the mod doesn't know them: {string.Join(", ", strange)}.");
        Plugin.L.LogInfo($"{file} read: {brushes} brushes, {map.Entities.Count} entities.");
        return level;
    }

    /// <summary>A door, ladder, water or trigger with its meshes, or null if there is nothing to it.</summary>
    private static Part PartOf(Entity e, MapFile map, Looks looks)
    {
        var part = new Part { Thing = Thing.From(e, UnitsPerMetre), Area = Area.Of(e, UnitsPerMetre) };
        if (part.Area.Empty) return null;
        var mid = part.Area.Middle;
        part.Thing.At = new Vector3(mid[0], mid[1], mid[2]);
        if (part.IsDoor || part.IsButton) part.Shape = DoorShape.Of(e, UnitsPerMetre);
        else if (!part.IsLadder && !part.IsWater) return part; // triggers aren't seen
        int n = 0;
        foreach (var p in Mesher.Build(e, map, UnitsPerMetre, looks.Size))
        {
            var surface = part.IsWater ? p.Surface & Surface.Seen : p.Surface;
            if (surface == Surface.None) continue;
            bool seen = (surface & Surface.Seen) != 0;
            part.Shape?.Turn(p);
            if (part.IsWater) Mesher.FromBelow(p);
            string name = $"{e.Class} {(seen ? p.Texture : "invisible")}";
            part.Walls.Add(new Wall
            {
                Name = $"{name} {++n}",
                Mesh = MeshOf(name, p.Points, p.Normals, p.Tangents, p.Uvs, p.Triangles),
                Material = !seen ? null : part.IsWater ? looks.Water(p.Texture, part.Thing.Num("alpha", 65f) / 100f) : looks.Material(p.Texture),
                Surface = surface
            });
        }
        return part;
    }

    public static Mesh MeshOf(string name, List<float> points, List<float> normals, List<float> tangents, List<float> uvs, List<int> triangles)
    {
        int n = points.Count / 3;
        var p = new Il2CppStructArray<Vector3>(n);
        var nn = new Il2CppStructArray<Vector3>(n);
        var uv = new Il2CppStructArray<Vector2>(n);
        for (int i = 0; i < n; i++)
        {
            p[i] = new Vector3(points[i * 3], points[i * 3 + 1], points[i * 3 + 2]);
            nn[i] = new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]);
            uv[i] = new Vector2(uvs[i * 2], uvs[i * 2 + 1]);
        }
        var m = Made.Add(new Mesh { name = "Map " + name, hideFlags = HideFlags.DontSave });
        if (n > 65000) m.indexFormat = IndexFormat.UInt32;
        m.vertices = p;
        m.normals = nn;
        m.uv = uv;
        if (tangents is not null)
        {
            var t = new Il2CppStructArray<Vector4>(n);
            for (int i = 0; i < n; i++) t[i] = new Vector4(tangents[i * 4], tangents[i * 4 + 1], tangents[i * 4 + 2], tangents[i * 4 + 3]);
            m.tangents = t;
        }
        var tri = new Il2CppStructArray<int>(triangles.Count);
        for (int i = 0; i < triangles.Count; i++) tri[i] = triangles[i];
        m.triangles = tri;
        m.RecalculateBounds();
        return m;
    }

    public static void Put(Wall w, Transform parent)
    {
        var go = new GameObject(w.Name) { layer = 0 };
        go.transform.SetParent(parent, false);
        if ((w.Surface & Surface.Seen) != 0)
        {
            go.AddComponent<MeshFilter>().sharedMesh = w.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = w.Material;
            r.lightProbeUsage = LightProbeUsage.Off;
        }
        if ((w.Surface & Surface.Solid) == 0) return;
        go.AddComponent<MeshCollider>().sharedMesh = w.Mesh;
        // The game's own part on level walls that answers steps and bullets (what it is made of: Surfaces).
        if ((w.Surface & Surface.Seen) != 0) go.AddComponent<FootstepEmitter>();
    }
}
