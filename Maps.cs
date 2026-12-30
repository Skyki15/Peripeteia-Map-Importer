using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapImporter;

/// <summary>A map file in the Maps folder.</summary>
internal sealed class MapEntry
{
    public string Name, Path;
    public bool IsModel => !Path.EndsWith(".map", StringComparison.OrdinalIgnoreCase) && !Path.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The Maps folder: which maps there are, and where a map's textures lie.</summary>
internal static class Maps
{
    private static readonly string[] Kinds = { ".map", ".vmf", ".glb", ".gltf", ".fbx" };
    private static readonly string[] Images = { ".png", ".jpg", ".jpeg" };

    public static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "MapImporter", "Maps");

    /// <summary>Every map, by name. TrenchBroom's own backups ("autosave") and the texture folders aren't looked into.</summary>
    public static List<MapEntry> Find()
    {
        var list = new List<MapEntry>();
        try
        {
            Directory.CreateDirectory(Folder);
            Look(Folder, list);
        }
        catch (Exception e) { Util.Warn("maps folder", e); }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    private static void Look(string folder, List<MapEntry> list)
    {
        foreach (var f in Directory.GetFiles(folder))
            if (Kinds.Contains(Path.GetExtension(f).ToLowerInvariant()))
                list.Add(new MapEntry { Name = Path.GetFileNameWithoutExtension(f), Path = f });
        foreach (var d in Directory.GetDirectories(folder))
        {
            string n = Path.GetFileName(d).ToLowerInvariant();
            if (n is not ("autosave" or "textures")) Look(d, list);
        }
    }

    /// <summary>
    /// The images a map can use, by the name the editor writes ("set/wall"): those in a textures folder next to the
    /// map come before those in Maps\textures. A name that isn't there is also looked for without its folder.
    /// </summary>
    public static Func<string, string> Textures(MapEntry map)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var byFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { Path.Combine(Path.GetDirectoryName(map.Path), "textures"), Path.Combine(Folder, "textures") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var f in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (!Images.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                string rel = Path.ChangeExtension(Path.GetRelativePath(root, f), null).Replace('\\', '/');
                byName.TryAdd(rel, f);
                byFile.TryAdd(Path.GetFileNameWithoutExtension(f), f);
            }
        }
        return name =>
        {
            name = name.Replace('\\', '/').Trim('/');
            if (name.StartsWith("textures/", StringComparison.OrdinalIgnoreCase)) name = name.Substring(9);
            if (Images.Contains(Path.GetExtension(name).ToLowerInvariant())) name = Path.ChangeExtension(name, null);
            return byName.TryGetValue(name, out var f) || byFile.TryGetValue(name.Substring(name.LastIndexOf('/') + 1), out f) ? f : null;
        };
    }
}
