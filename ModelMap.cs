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
/// walls is said by the names of empties: "player", "npc Basic Rifleman", "item Medkit", "light 10", "sun". Empties called
/// "patrol" hung under an NPC are the points it walks to.
/// </summary>
internal static class ModelMap
{
    public static Level Read(MapEntry entry)
    {
        bool fbx = entry.Path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
        ModelData md = fbx ? Fbx.Load(entry.Path) : Gltf.Load(entry.Path);
        var level = new Level { Entry = entry };
        var looks = new Looks(Maps.Textures(entry));
        float k = 1f / md.UnitsPerMetre;
        int glass = 0;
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
            var mesh = World.MeshOf(name, points, normals, null, uvs, order);
            if (!md.HasNormals) mesh.RecalculateNormals();
            if (md.Glass[s]) glass++;
            level.Walls.Add(new Wall
            {
                Name = $"{name} {s + 1}",
                Mesh = mesh,
                Material = MaterialOf(md, s, looks, materials, pictures),
                Surface = md.Parts[s] is { } part && part.StartsWith("NOCOL", StringComparison.Ordinal) ? Surface.Seen : Surface.Both
            });
        }
        if (level.Walls.Count == 0) throw new MapException("there are no meshes in it");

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
                level.Things.Add(t);
            }

        Plugin.L.LogInfo($"{Path.GetFileName(entry.Path)} read: {md.Tris.Count} pieces, {md.Nodes.Count} nodes, {level.Things.Count} of them with a meaning. {md.Info}");
        if (glass > 0) Plugin.L.LogInfo($"{glass} piece(s) of glass: shown solid, see-through glass isn't supported yet.");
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
            case "patrol": t.Class = "patrol"; break;
            case "light":
                // Metres here, map units in a .map.
                t.Class = "light";
                if (Entity.Number(rest, out double reach)) t.Keys["light"] = (reach * World.UnitsPerMetre).ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case "sun":
                t.Class = "light_sun";
                if (rest.Length > 0) t.Keys["light"] = rest;
                break;
            default: return null;
        }
        return t;
    }

    private static Material MaterialOf(ModelData md, int s, Looks looks, Dictionary<string, Material> made, Dictionary<byte[], Texture2D> pictures)
    {
        string key = $"{md.MatNames[s]}|{(md.Textures[s] is { } b ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b) : 0)}|{md.Colors[s]}";
        if (made.TryGetValue(key, out var have)) return have;
        Texture2D picture = null;
        var bytes = md.Textures[s];
        if (bytes is { Length: > 0 } && !pictures.TryGetValue(bytes, out picture))
            pictures[bytes] = picture = Looks.Decode(bytes, md.MatNames[s]);
        bool holes = picture is not null && !md.Glass[s]
                     && (md.AlphaModes[s] is ModelData.AlphaCutout or ModelData.AlphaBlend || md.AlphaModes[s] == ModelData.AlphaAuto && Looks.HasAlpha(bytes));
        var c = md.Colors[s];
        var m = looks.Make(md.MatNames[s], picture, holes, new Color(c.r, c.g, c.b, 1f), md.AlphaModes[s] == ModelData.AlphaCutout ? md.Cutoffs[s] : 0.5f);
        made[key] = m;
        return m;
    }
}
