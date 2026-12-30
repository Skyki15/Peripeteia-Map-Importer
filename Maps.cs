using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapImporter;

/// <summary>A map file in the Maps folder.</summary>
internal sealed class MapEntry
{
    public string Name, Path;
    /// <summary>A map in squares, loaded around her while she walks.</summary>
    public bool IsBig => Path.EndsWith(".blocks", StringComparison.OrdinalIgnoreCase);
    public bool IsModel => !IsBig && !Path.EndsWith(".map", StringComparison.OrdinalIgnoreCase) && !Path.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The Maps folder: which maps there are, and where a map's textures lie.</summary>
internal static class Maps
{
    private static readonly string[] Kinds = { ".map", ".vmf", ".glb", ".gltf", ".fbx", ".blocks" };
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

    /// <summary>Throws if the map can't be read. A model isn't looked into: that takes as long as loading it.</summary>
    public static void Check(MapEntry map)
    {
        if (map.IsBig) BlockFile.Open(map.Path);
        else if (!map.IsModel) MapFile.Load(map.Path);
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

    /// <summary>The picture of a map's sky, or null: the one the map names, else the one with the map's own name.</summary>
    public static string Sky(MapEntry map, string wanted)
    {
        string here = Path.GetDirectoryName(map.Path);
        string First(string folder, string name)
        {
            if (Images.Contains(Path.GetExtension(name).ToLowerInvariant())) name = Path.ChangeExtension(name, null);
            foreach (var end in Images)
                if (File.Exists(Path.Combine(folder, name + end))) return Path.Combine(folder, name + end);
            return null;
        }
        if (wanted.Length > 0) return First(here, wanted) ?? First(Folder, wanted) ?? Textures(map)(wanted);
        return First(here, map.Name + ".sky");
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
