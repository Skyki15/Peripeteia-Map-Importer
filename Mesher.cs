using System;
using System.Collections.Generic;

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

    /// <summary>Brush entities that aren't walls: areas that do something, which this version doesn't have.</summary>
    private static bool Wall(Entity e) => !e.Class.StartsWith("trigger", StringComparison.OrdinalIgnoreCase);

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
            if (!Wall(e)) continue;
            foreach (var b in e.Brushes)
            {
                var faces = Geometry.Faces(b);
                if (faces.Count == 0)
                {
                    map.Warnings.Add($"line {b.Line}: a brush whose sides don't close a body, left out");
                    continue;
                }
                brushes++;
                foreach (var f in faces) Add(f, unitsPerMetre, size, pieces, order);
            }
        }
        return order;
    }

    private static void Add(Face f, double units, Func<string, (int w, int h)> size,
        Dictionary<(string, int, int, int), Piece> pieces, List<Piece> order)
    {
        var s = f.Side;
        var kind = Kind(s.Texture);
        if (kind == Surface.None) return;

        V3 mid = new(0, 0, 0);
        foreach (var p in f.Points) mid += p;
        mid *= 1.0 / f.Points.Count / units;
        string name = kind == Surface.Both ? s.Texture.ToLowerInvariant() : "";
        var key = (name, (int)Math.Floor(mid.X / Block), (int)Math.Floor(mid.Y / Block), (int)Math.Floor(mid.Z / Block));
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

    private static double[] Dir(V3 v) => new[] { -v.Y, v.Z, v.X };
    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] Cross(double[] a, double[] b) =>
        new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
}
