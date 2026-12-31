using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MapImporter;

/// <summary>Tells the game what the walls of the map being played are made of (see <see cref="Stuff"/>).</summary>
internal static class Surfaces
{
    private static readonly HashSet<string> Used = new(StringComparer.Ordinal); // the names of the map's materials
    private static IntPtr _told;

    public static void Clear()
    {
        Used.Clear();
        _told = IntPtr.Zero;
    }

    /// <summary>The map's walls are read: these are the materials in it.</summary>
    public static void Note(IEnumerable<Wall> walls)
    {
        foreach (var w in walls)
            if ((w.Surface & Surface.Solid) != 0 && Util.Alive(w.Material)) Used.Add(w.Material.name);
        string told = Stuff.Told(Used);
        Plugin.L.LogInfo(told.Length > 0 ? $"Surfaces: {told}. The rest is concrete." : "Surfaces: all concrete.");
    }

    /// <summary>
    /// The game's list of materials and surfaces is ready (FootstepController.onStart, which every wall calls before it is
    /// asked for its own): the map's are added to it.
    /// </summary>
    public static void Ready(FootstepController c)
    {
        if (Used.Count == 0 || c.Pointer == _told) return;
        var list = c.MaterialsDictionary;
        if (list is null) return;
        _told = c.Pointer;
        int has = c.effectManagers?.Length ?? 0; // one per surface
        if (has != Stuff.Names.Length)
        {
            Plugin.L.LogWarning($"The game has {has} surfaces, not {Stuff.Names.Length}: all walls stay concrete.");
            return;
        }
        int n = 0;
        foreach (var name in Used)
        {
            int s = Stuff.Of(name);
            if (s == 0 || list.ContainsKey(name)) continue; // one named like a material of the game's is what that is
            list.Add(name, s);
            n++;
        }
        Plugin.L.LogInfo($"{n} of the map's materials aren't concrete, the game knows now.");
    }

    /// <summary>For something of several walls that is one thing to the game, like a door: what the biggest is made of.</summary>
    public static int Of(IEnumerable<Wall> walls)
    {
        var w = walls.Where(w => Util.Alive(w.Material)).OrderByDescending(w => w.Mesh.bounds.size.sqrMagnitude).FirstOrDefault();
        return w is null ? 0 : Stuff.Of(w.Material.name);
    }
}
