using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace MapImporter;

/// <summary>The map maker's own models placed in a map (the entity "model"): .glb, .gltf and .fbx files from the folder "models".</summary>
internal static class Models
{
    /// <summary>Adds their pieces to the map's walls. A model placed many times is read and kept only once.</summary>
    public static void Put(Level level, Looks looks)
    {
        var wanted = level.Things.Where(t => t.Is("model")).ToList();
        if (wanted.Count == 0) return;
        string map = level.Entry.Name;
        var find = Maps.Models(level.Entry);
        var read = new Dictionary<string, List<Wall>>(StringComparer.OrdinalIgnoreCase);
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int put = 0;
        foreach (var t in wanted)
        {
            string name = t.Text("file");
            if (name.Length == 0)
            {
                Plugin.L.LogWarning($"{map}: the model at {t.Where} has no file name, left out.");
                continue;
            }
            string file = find(name);
            if (file is null) { missing.Add(name); continue; }
            if (!read.TryGetValue(file, out var pieces))
            {
                try
                {
                    var md = ModelMap.Load(file);
                    pieces = ModelMap.Pieces(md, looks, out int glass);
                    Plugin.L.LogInfo($"Model {Path.GetFileName(file)}: {pieces.Count} pieces.{(glass > 0 ? $" {glass} panes of glass." : "")} {md.Info}");
                }
                catch (Exception e) { Plugin.L.LogWarning($"{map}: the model {Path.GetFileName(file)} can't be read: {e.Message}"); }
                read[file] = pieces;
            }
            if (pieces is null) continue;
            float size = t.Num("size", 100f) / 100f;
            if (!(size > 0f)) size = 1f;
            bool solid = t.On("solid", true);
            foreach (var p in pieces)
            {
                var surface = solid ? p.Surface : p.Surface & Surface.Seen;
                level.Walls.Add(new Wall { Name = p.Name, Mesh = p.Mesh, Material = p.Material, Surface = surface, Moved = true, At = t.At + t.Turn * (p.At * size), Turn = t.Turn, Size = size, Sheer = p.Sheer, Hits = solid ? p.Hits : null });
            }
            put++;
        }
        Plugin.L.LogInfo($"Models: {put} of {wanted.Count} placed, from {read.Count(r => r.Value is not null)} files.");
        if (missing.Count > 0)
            Plugin.L.LogWarning($"{map}: model(s) not found: {string.Join(", ", missing)}. They belong into {Path.Combine(Maps.Folder, "models")} as GLB, GLTF or FBX.");
    }
}
