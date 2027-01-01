using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PeriImporter;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// A whole map made in Blender or the like (.glb, .gltf, .fbx), read by Shibsol's readers. What the map contains besides
/// walls is said by the names of empties: "player", "npc Basic Rifleman", "item Medkit", "furniture Table", "light 10", "sun".
/// Empties called "patrol" hung under an NPC are the points it walks to.
/// </summary>
internal static class ModelMap
{
    private const int MostPanes = 1000;

    private static bool IsFbx(string path) => path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

    public static ModelData Load(string path) => IsFbx(path) ? Fbx.Load(path) : Gltf.Load(path);

    /// <summary>A model's meshes, in metres and the game's directions: its front looks along z.</summary>
    public static List<Wall> Pieces(ModelData md, Looks looks, out int glass)
    {
        var walls = new List<Wall>();
        float k = 1f / md.UnitsPerMetre;
        glass = 0;
        var materials = new Dictionary<string, Material>();
        var pictures = new Dictionary<byte[], Texture2D>();

        for (int s = 0; s < md.Tris.Count; s++)
        {
            var tris = md.Tris[s];
            if (tris.Count < 3) continue;
            // Only the corners this piece uses. The files' axes are right-handed, the game's left-handed: x is turned
            // round, and with it the order of the corners (else everything would be mirrored).
            var own = new Dictionary<int, int>();
            var points = new List<float>();
            var normals = new List<float>();
            var uvs = new List<float>();
            var order = new List<int>(tris.Count);
            for (int i = 0; i + 2 < tris.Count; i += 3)
                foreach (int v in new[] { tris[i], tris[i + 2], tris[i + 1] })
                {
                    if (!own.TryGetValue(v, out int at))
                    {
                        own[v] = at = points.Count / 3;
                        var p = md.Verts[v];
                        points.Add(-p.x * k); points.Add(p.y * k); points.Add(p.z * k);
                        var n = v < md.Normals.Count ? md.Normals[v] : Vector3.zero;
                        normals.Add(-n.x); normals.Add(n.y); normals.Add(n.z);
                        var uv = v < md.UVs.Count ? md.UVs[v] : Vector2.zero;
                        uvs.Add(uv.x); uvs.Add(uv.y);
                    }
                    order.Add(at);
                }

            string name = md.MatNames[s].Length > 0 ? md.MatNames[s] : "model";
            var solid = md.Parts[s] is { } part && part.StartsWith("NOCOL", StringComparison.Ordinal) ? Surface.Seen : Surface.Both;
            var material = MaterialOf(md, s, looks, materials, pictures, out bool holes);
            if (md.Glass[s])
            {
                // Every pane breaks on its own. Somebody's tower of glass stays whole, or each would be one more thing to keep.
                var panes = PaneShape.Apart(points, normals, uvs, order);
                foreach (var c in panes)
                {
                    if (!PaneShape.Closed(c.Points, c.Triangles)) Behind(c.Points, c.Normals, c.Uvs, c.Triangles);
                    var pane = World.MeshOf(name, c.Points, c.Normals, null, c.Uvs, c.Triangles);
                    if (!md.HasNormals) pane.RecalculateNormals();
                    walls.Add(new Wall
                    {
                        Name = $"{name} {s + 1}", Mesh = pane, Material = material, Surface = solid, Moved = true, At = new Vector3(c.Middle[0], c.Middle[1], c.Middle[2]), Turn = Quaternion.identity,
                        Sheer = true, Hits = solid == Surface.Both ? panes.Count > MostPanes ? 0 : 1 : null
                    });
                    glass++;
                }
                continue;
            }
            // Leaves, fences and the like are flat: they need a second side to be seen from behind.
            if (holes && md.DoubleSided[s]) Behind(points, normals, uvs, order);

            var mesh = World.MeshOf(name, points, normals, null, uvs, order);
            if (!md.HasNormals) mesh.RecalculateNormals();
            walls.Add(new Wall
            {
                Name = $"{name} {s + 1}",
                Mesh = mesh,
                Material = material,
                Surface = solid
            });
        }
        if (walls.Count == 0) throw new MapException("there are no meshes in it");
        return walls;
    }

    /// <summary>
    /// Adds the other side. Its light is the front's in a mirror: a fence is lit from where it's seen, and leaves whose
    /// light was made to come from above, as it's usual for them, keep it.
    /// </summary>
    internal static void Behind(List<float> points, List<float> normals, List<float> uvs, List<int> order)
    {
        int corners = points.Count / 3, count = order.Count;
        var flat = new Vector3[corners]; // which way the triangles at a corner look
        Vector3 P(int i) => new(points[i * 3], points[i * 3 + 1], points[i * 3 + 2]);
        for (int i = 0; i + 2 < count; i += 3)
        {
            var (a, b, c) = (P(order[i]), P(order[i + 1]), P(order[i + 2]));
            float ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z, vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z;
            for (int k = 0; k < 3; k++)
            {
                var f = flat[order[i + k]];
                flat[order[i + k]] = new Vector3(f.x + uy * vz - uz * vy, f.y + uz * vx - ux * vz, f.z + ux * vy - uy * vx);
            }
            order.Add(order[i] + corners);
            order.Add(order[i + 2] + corners);
            order.Add(order[i + 1] + corners);
        }
        for (int i = 0; i < corners; i++)
        {
            var (p, f) = (P(i), flat[i]);
            float nx = normals[i * 3], ny = normals[i * 3 + 1], nz = normals[i * 3 + 2], l = f.x * f.x + f.y * f.y + f.z * f.z;
            float d = l > 0f ? 2f * (nx * f.x + ny * f.y + nz * f.z) / l : 0f;
            points.Add(p.x); points.Add(p.y); points.Add(p.z);
            normals.Add(nx - d * f.x); normals.Add(ny - d * f.y); normals.Add(nz - d * f.z);
            uvs.Add(uvs[i * 2]); uvs.Add(uvs[i * 2 + 1]);
        }
    }

    public static Level Read(MapEntry entry)
    {
        bool fbx = IsFbx(entry.Path);
        var md = Load(entry.Path);
        var level = new Level { Entry = entry };
        level.Looks = new Looks(Maps.Textures(entry));
        level.Walls.AddRange(Pieces(md, level.Looks, out int glass));
        float k = 1f / md.UnitsPerMetre;

        // The way an empty looks: glTF turns Blender's own axes round with the file (front = +z), FBX leaves them (front = -y).
        foreach (var n in md.Nodes)
            if (!n.HasMesh && Of(n, k, fbx) is { } t && !t.Is("patrol"))
            {
                if (t.Is("npc"))
                {
                    var stops = md.Nodes.Where(p => p.Parent >= 0 && md.Nodes[p.Parent] == n && Of(p, k, fbx) is { } c && c.Is("patrol"))
                        .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => Of(p, k, fbx).At).ToList();
                    if (stops.Count > 0) t.Route = stops;
                }
                if (t.Is("worldspawn"))
                    foreach (var (key, value) in t.Keys) level.World.Keys[key] = value; // what goes for the whole map
                else level.Things.Add(t);
            }

        Plugin.L.LogInfo($"{Path.GetFileName(entry.Path)} read: {md.Tris.Count} pieces, {md.Nodes.Count} nodes, {level.Things.Count} of them with a meaning. {md.Info}");
        if (glass > 0) Plugin.L.LogInfo($"{glass} panes of glass.");
        return level;
    }

    /// <summary>What an empty's name says, or null. Blender's ".001" behind a name doesn't count.</summary>
    internal static Thing Of(ModelNode n, float metres, bool fbx)
    {
        string name = Regex.Replace(n.Name.Trim(), @"\.\d{3,}$", "");
        int gap = name.IndexOf(' ');
        string head = (gap < 0 ? name : name.Substring(0, gap)).ToLowerInvariant(), rest = gap < 0 ? "" : name.Substring(gap + 1).Trim();
        var front = fbx ? n.World.Dir(0f, -1f, 0f) : n.World.Dir(0f, 0f, 1f);
        var t = new Thing
        {
            At = new Vector3(-n.World.m03 * metres, n.World.m13 * metres, n.World.m23 * metres),
            Yaw = (float)(Math.Atan2(-front.x, front.z) * 180 / Math.PI)
        };
        switch (head)
        {
            case "player": t.Class = "info_player_start"; break;
            case "npc":
                t.Class = "npc";
                if (rest.StartsWith("friendly ", StringComparison.OrdinalIgnoreCase))
                {
                    rest = rest.Substring(9).Trim();
                    t.Keys["hostile"] = "0";
                }
                t.Keys["name"] = rest;
                break;
            case "item": t.Class = "item"; t.Keys["name"] = rest; break;
            case "furniture": t.Class = "furniture"; t.Keys["name"] = rest; break;
            case "patrol": t.Class = "patrol"; break;
            case "light":
                // Metres here, map units in a .map.
                t.Class = "light";
                if (Entity.Number(rest, out double reach)) t.Keys["light"] = (reach * World.UnitsPerMetre).ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case "music": t.Class = "worldspawn"; t.Keys["song"] = rest; break;
            case "norain": t.Class = "worldspawn"; t.Keys["rain"] = "0"; break;
            case "sound": t.Class = "sound"; t.Keys["sound"] = rest; break;
            case "sun":
                t.Class = "light_sun";
                if (rest.Length > 0) t.Keys["light"] = rest;
                break;
            default: return null;
        }
        return t;
    }

    private static Material MaterialOf(ModelData md, int s, Looks looks, Dictionary<string, Material> made, Dictionary<byte[], Texture2D> pictures, out bool holes)
    {
        string key = $"{md.MatNames[s]}|{(md.Textures[s] is { } b ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b) : 0)}|{md.Colors[s]}";
        Texture2D picture = null;
        var bytes = md.Textures[s];
        if (bytes is { Length: > 0 } && !pictures.TryGetValue(bytes, out picture))
            pictures[bytes] = picture = Looks.Decode(bytes, md.MatNames[s]);
        float cutoff = md.AlphaModes[s] == ModelData.AlphaCutout ? md.Cutoffs[s] : 0.5f;
        holes = picture is not null && !md.Glass[s]
                     && (md.AlphaModes[s] is ModelData.AlphaCutout or ModelData.AlphaBlend || md.AlphaModes[s] == ModelData.AlphaAuto && Looks.HasAlpha(bytes)) && Looks.Pierced(picture, cutoff);
        if (made.TryGetValue(key, out var have)) return have;
        var c = md.Colors[s];
        var m = md.Glass[s] ? looks.Glass(md.MatNames[s], picture, c, picture is not null && Looks.Faint(picture) ? 1f : c.a) : looks.Make(md.MatNames[s], picture, holes, new Color(c.r, c.g, c.b, 1f), cutoff);
        made[key] = m;
        return m;
    }
}
