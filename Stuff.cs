using System;
using System.Collections.Generic;
using System.Linq;

namespace MapImporter;

/// <summary>
/// What a wall is made of, which decides its bullet holes and steps. The game knows it by the names of its own materials
/// and takes everything else for concrete, so a map's textures say it themselves: by their folder ("wood/planks") or, if
/// that says nothing, by their name ("mine/old_wood").
/// </summary>
internal static class Stuff
{
    /// <summary>The game's own list (FootstepController.FootstepMaterials), the same and in this order in every level.</summary>
    public static readonly string[] Names = { "concrete", "metal", "wood", "carpet", "wet", "tile", "dirt", "gravel", "grass", "glass", "paper", "flesh", "sofa" };

    public static readonly int Glass = Number("glass");

    private const string Starter = "starter"; // our own textures, whose names don't all say it

    /// <summary>The number of a texture's surface in the game's list, 0 (concrete) if nothing says what it is.</summary>
    public static int Of(string texture)
    {
        var parts = texture.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return 0;
        string file = parts[^1];
        if (parts.Length > 1 && parts[^2].Equals(Starter, StringComparison.OrdinalIgnoreCase))
            switch (file.ToLowerInvariant())
            {
                case "door": return Number("wood");
                case "grate": case "ladder": return Number("metal");
                case "ground": return Number("dirt");
                case "water": return Number("wet");
            }
        for (int i = parts.Length - 2; i >= 0; i--)
            if (Said(parts[i]) is >= 0 and var folder) return folder;
        return Math.Max(0, Said(file));
    }

    private static int Number(string name) => Array.IndexOf(Names, name);

    /// <summary>The first word in it that is a surface, also in the plural, or -1.</summary>
    private static int Said(string s)
    {
        foreach (var w in Words(s))
        {
            int n = Number(w);
            if (n < 0 && w.EndsWith('s')) n = Number(w[..^1]);
            if (n >= 0) return n;
        }
        return -1;
    }

    /// <summary>"OldWood_01" is "old" and "wood".</summary>
    private static IEnumerable<string> Words(string s)
    {
        int from = 0;
        for (int i = 0; i <= s.Length; i++)
        {
            bool letter = i < s.Length && char.IsLetter(s[i]);
            if (letter && !(i > from && char.IsUpper(s[i]) && char.IsLower(s[i - 1]))) continue;
            if (i > from) yield return s[from..i].ToLowerInvariant();
            from = letter ? i : i + 1;
        }
    }

    /// <summary>For the log: "wood: starter/wood; metal: ...", without those that are concrete.</summary>
    public static string Told(IEnumerable<string> textures) =>
        string.Join("; ", textures.GroupBy(Of).Where(g => g.Key > 0).OrderBy(g => g.Key).Select(g => $"{Names[g.Key]}: {string.Join(", ", g.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))}"));
}
