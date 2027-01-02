using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace MapImporter;

/// <summary>Something placed in a map that isn't a wall, in the game's own metres and directions.</summary>
internal sealed class Thing
{
    public string Class;
    public Dictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase);
    public Vector3 At;
    public float Yaw;
    /// <summary>Tipped forward and to its left, for models and furniture.</summary>
    public float Pitch, Roll;
    /// <summary>Where it walks (a model map gives them right away, a .map by names: see <see cref="Things.Route"/>).</summary>
    public List<Vector3> Route;

    public Quaternion Turn => Quaternion.Euler(Pitch, Yaw, Roll);

    /// <summary>With a name it only comes when a button, trigger or talk calls it (see <see cref="Things.AtOnce"/>).</summary>
    public bool Comes => Is("npc") || Is("item") || Is("furniture") || Is("note");

    public bool Is(string c) => string.Equals(Class, c, StringComparison.OrdinalIgnoreCase);
    public string Text(string key, string or = "") => Keys.TryGetValue(key, out var v) && v.Trim().Length > 0 ? v.Trim() : or;
    public float Num(string key, float or) => Keys.TryGetValue(key, out var v) && Entity.Number(v, out double d) ? (float)d : or;
    public bool On(string key, bool or) => Num(key, or ? 1f : 0f) != 0f;
    public string Where => string.Format(CultureInfo.InvariantCulture, "{0:0.#} {1:0.#} {2:0.#}", At.x, At.y, At.z);

    /// <summary>A colour as the editors write it: "255 200 150", or the same from 0 to 1.</summary>
    public Color Tint(string key)
    {
        if (!Keys.TryGetValue(key, out var v)) return Color.white;
        var p = v.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 3 || !Entity.Number(p[0], out double r) || !Entity.Number(p[1], out double g) || !Entity.Number(p[2], out double b)) return Color.white;
        double top = Math.Max(r, Math.Max(g, b));
        if (top <= 0) return Color.white;
        if (top > 1) { r /= 255; g /= 255; b /= 255; }
        return new Color((float)r, (float)g, (float)b, 1f);
    }

    /// <summary>A .map's entity. Its angle turns left from the map's x axis, the game's turns right from forward.</summary>
    public static Thing From(Entity e, double unitsPerMetre)
    {
        var p = Mesher.Place(e.Origin, unitsPerMetre);
        var angles = e.Nums("angles", 3); // pitch yaw roll, as Quake 3 and Half-Life have it
        var t = new Thing
        {
            Class = e.Class,
            Keys = e.Keys,
            At = new Vector3(p[0], p[1], p[2]),
            Yaw = -(float)(e.Has("angle") || angles is null ? e.Num("angle", 0) : angles[1])
        };
        if (angles is not null && (t.Is("model") || t.Is("furniture")))
        {
            t.Pitch = (float)angles[0];
            t.Yaw = -(float)angles[1];
            t.Roll = -(float)angles[2];
        }
        return t;
    }
}
