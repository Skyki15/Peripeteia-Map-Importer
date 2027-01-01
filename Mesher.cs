using System;
using System.Collections.Generic;
using System.Linq;

namespace MapImporter;

/// <summary>What a texture name means for a side: seen, solid, or neither.</summary>
[Flags]
internal enum Surface { None = 0, Seen = 1, Solid = 2, Both = 3 }

/// <summary>A piece of the map with one texture, in the game's metres, ready to become a mesh.</summary>
internal sealed class Piece
{
    public string Texture;
    public Surface Surface;
    public readonly List<float> Points = new(), Normals = new(), Tangents = new(), Uvs = new();
    public readonly List<int> Triangles = new();
    public int Corners => Points.Count / 3;
}

/// <summary>
/// Turns a map's brushes into pieces: one per texture and 32 m block, so the game only draws what's in view.
/// The map's axes (x forward, y left, z up) become the game's (z forward, x right, y up).
/// </summary>
internal static class Mesher
{
    private const double Block = 32;

    /// <summary>Textures with a meaning, by the last part of their name, as in the Quake games.</summary>
    public static Surface Kind(string texture)
    {
        string n = texture.Substring(texture.LastIndexOf('/') + 1).ToLowerInvariant();
        switch (n)
        {
            case "clip": case "playerclip": case "sky": return Surface.Solid;
            case "nodraw": case "caulk": return Surface.Solid;
            case "skip": case "hint": case "hintskip": case "origin": case "trigger": case "null": return Surface.None;
            // Hammer's own, in the folder "tools".
            case "toolsnodraw": case "toolsclip": case "toolsplayerclip": case "toolsinvisible": case "toolsblockbullets":
            case "toolsskybox": case "toolsskybox2d": return Surface.Solid;
            case "toolsskip": case "toolshint": case "toolstrigger": case "toolsareaportal": case "toolsoccluder": case "toolsorigin":
            case "toolsfog": case "toolsinvisibleladder": case "toolsblocklight": case "toolsblock_los": case "toolsnpcclip":
            case "toolscontrolclip": case "toolsgrenadeclip": return Surface.None;
            default: return Surface.Both;
        }
    }

    /// <summary>Brush entities that aren't walls: they move, do something, or aren't solid. The mod builds each one by itself.</summary>
    public static bool IsPart(string c) => c.ToLowerInvariant() is "func_door" or "func_door_rotating" or "func_button" or "func_container" or "func_glass" or "func_lift" or "func_ladder"
        or "func_water" or "func_water_analog" || c.StartsWith("trigger", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A block with nothing but glass on it is a window, also if it isn't tied to anything: each of them becomes one of its
    /// own. Says how many.
    /// </summary>
    public static int Windows(MapFile map, Predicate<string> glass)
    {
        var found = new List<Entity>();
        foreach (var e in map.Entities)
        {
            if (IsPart(e.Class)) continue;
            e.Brushes.RemoveAll(b =>
            {
                var seen = b.Sides.Where(s => Kind(s.Texture) == Surface.Both).ToList();
                if (seen.Count == 0 || !seen.TrueForAll(s => glass(s.Texture))) return false;
                var w = new Entity { Line = b.Line };
                w.Keys["classname"] = "func_glass";
                w.Brushes.Add(b);
                found.Add(w);
                return true;
            });
        }
        map.Entities.AddRange(found);
        return found.Count;
    }

    /// <summary>A brush that only marks a door's hinge with its middle, as in the Quake games.</summary>
    public static bool IsOrigin(Brush b) => b.Sides.TrueForAll(s => s.Texture.Substring(s.Texture.LastIndexOf('/') + 1).ToLowerInvariant() is "origin" or "toolsorigin");

    public static float[] Place(V3 p, double unitsPerMetre) =>
        new[] { (float)(-p.Y / unitsPerMetre), (float)(p.Z / unitsPerMetre), (float)(p.X / unitsPerMetre) };

    /// <summary>
    /// The map's pieces. <paramref name="size"/> gives a texture's width and height in pixels.
    /// </summary>
    public static List<Piece> Build(MapFile map, double unitsPerMetre, Func<string, (int w, int h)> size, out int brushes)
    {
        var pieces = new Dictionary<(string, int, int, int), Piece>();
        var order = new List<Piece>();
        brushes = 0;
        foreach (var e in map.Entities)
        {
            if (!IsPart(e.Class)) Add(e, map, unitsPerMetre, size, Block, pieces, order, ref brushes);
        }
        return order;
    }

    /// <summary>The pieces of one entity's brushes, one per texture.</summary>
    public static List<Piece> Build(Entity e, MapFile map, double unitsPerMetre, Func<string, (int w, int h)> size)
    {
        var order = new List<Piece>();
        int n = 0;
        Add(e, map, unitsPerMetre, size, double.PositiveInfinity, new Dictionary<(string, int, int, int), Piece>(), order, ref n);
        return order;
    }

    private static void Add(Entity e, MapFile map, double unitsPerMetre, Func<string, (int w, int h)> size, double block,
        Dictionary<(string, int, int, int), Piece> pieces, List<Piece> order, ref int brushes)
    {
        foreach (var b in e.Brushes)
        {
            var faces = Geometry.Faces(b);
            if (faces.Count == 0)
            {
                map.Warnings.Add($"line {b.Line}: a brush whose sides don't close a body, left out");
                continue;
            }
            brushes++;
            foreach (var f in faces) Add(f, unitsPerMetre, size, block, pieces, order);
        }
    }

    private static void Add(Face f, double units, Func<string, (int w, int h)> size, double block,
        Dictionary<(string, int, int, int), Piece> pieces, List<Piece> order)
    {
        var s = f.Side;
        var kind = Kind(s.Texture);
        if (kind == Surface.None) return;

        V3 mid = new(0, 0, 0);
        foreach (var p in f.Points) mid += p;
        mid *= 1.0 / f.Points.Count / units;
        string name = kind == Surface.Both ? s.Texture.ToLowerInvariant() : "";
        var key = (name, (int)Math.Floor(mid.X / block), (int)Math.Floor(mid.Y / block), (int)Math.Floor(mid.Z / block));
        if (!pieces.TryGetValue(key, out var piece) || piece.Corners > 60000)
        {
            piece = new Piece { Texture = kind == Surface.Both ? s.Texture : "", Surface = kind };
            pieces[key] = piece;
            order.Add(piece);
        }

        var (w, h) = size(s.Texture);
        var n = Dir(s.Normal);
        // The texture's own directions on the side, for normal maps: along it, and whether it's mirrored.
        V3 along = (s.U - s.Normal * V3.Dot(s.U, s.Normal)).Unit;
        if (along.Length < 0.5) along = V3.Cross(s.Normal, new V3(0.36, 0.48, 0.8)).Unit;
        var t = Dir(along);
        var up = Dir(s.V * -1);
        double side = Dot(Cross(n, t), up) < 0 ? -1 : 1;

        int first = piece.Corners;
        foreach (var p in f.Points)
        {
            piece.Points.AddRange(Place(p, units));
            piece.Normals.Add((float)n[0]); piece.Normals.Add((float)n[1]); piece.Normals.Add((float)n[2]);
            piece.Tangents.Add((float)t[0]); piece.Tangents.Add((float)t[1]); piece.Tangents.Add((float)t[2]); piece.Tangents.Add((float)side);
            piece.Uvs.Add((float)((V3.Dot(p, s.U) + s.OffU) / w));
            piece.Uvs.Add((float)(-(V3.Dot(p, s.V) + s.OffV) / h)); // images count from the top, the game from the bottom
        }
        // The outline runs counter-clockwise seen from outside; the game takes clockwise triangles for the front.
        for (int i = 1; i + 1 < f.Points.Count; i++)
        {
            piece.Triangles.Add(first);
            piece.Triangles.Add(first + i + 1);
            piece.Triangles.Add(first + i);
        }
    }

    /// <summary>Water is seen from below too: its upper side a second time, the other way round.</summary>
    public static void FromBelow(Piece p)
    {
        var lids = new List<int>();
        for (int i = 0; i < p.Triangles.Count; i += 3)
            if (p.Normals[p.Triangles[i] * 3 + 1] > 0.7f) lids.AddRange(new[] { p.Triangles[i], p.Triangles[i + 1], p.Triangles[i + 2] });
        for (int i = 0; i < lids.Count; i += 3)
            foreach (int c in new[] { lids[i], lids[i + 2], lids[i + 1] })
            {
                p.Triangles.Add(p.Corners);
                for (int k = 0; k < 3; k++) p.Normals.Add(-p.Normals[c * 3 + k]);
                for (int k = 0; k < 4; k++) p.Tangents.Add(p.Tangents[c * 4 + k]);
                for (int k = 0; k < 2; k++) p.Uvs.Add(p.Uvs[c * 2 + k]);
                p.Points.AddRange(new[] { p.Points[c * 3], p.Points[c * 3 + 1], p.Points[c * 3 + 2] });
            }
    }

    public static double[] Dir(V3 v) => new[] { -v.Y, v.Z, v.X };
    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] Cross(double[] a, double[] b) =>
        new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
}
