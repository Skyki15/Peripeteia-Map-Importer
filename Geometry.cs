using System;
using System.Collections.Generic;

namespace MapImporter;

/// <summary>One visible side of a brush: its outline in map units, running round it, and the side it's from.</summary>
internal sealed class Face
{
    public Side Side;
    public List<V3> Points;
}

/// <summary>Turns brushes (planes) into faces (outlines).</summary>
internal static class Geometry
{
    private const double Big = 1 << 20;
    private const double Near = 0.01;

    /// <summary>
    /// The faces of a brush: every side starts as a huge square on its plane and is cut off by all the other planes.
    /// Empty if the planes don't close a body.
    /// </summary>
    public static List<Face> Faces(Brush b)
    {
        var faces = Cut(b.Sides, 1);
        // Written the other way round (planes looking into the brush)?
        if (faces.Count < 4) faces = Cut(b.Sides, -1);
        return faces.Count < 4 ? new List<Face>() : faces;
    }

    private static List<Face> Cut(List<Side> sides, int sign)
    {
        var faces = new List<Face>();
        for (int i = 0; i < sides.Count; i++)
        {
            var s = sides[i];
            V3 n = s.Normal * sign;
            double d = s.Dist * sign;
            var poly = Square(n, d);
            for (int j = 0; j < sides.Count && poly.Count > 0; j++)
            {
                if (j == i) continue;
                V3 m = sides[j].Normal * sign;
                double e = sides[j].Dist * sign;
                // The same plane twice: only the first of the two keeps its face.
                if (V3.Dot(n, m) > 1 - 1e-9 && Math.Abs(d - e) < Near)
                {
                    if (j < i) poly.Clear();
                    continue;
                }
                poly = Clip(poly, m, e);
            }
            Tidy(poly);
            if (poly.Count < 3) continue;
            faces.Add(new Face { Side = sign > 0 ? s : Turned(s), Points = poly });
        }
        // A body that isn't closed still has corners of the huge squares.
        foreach (var f in faces)
            foreach (var p in f.Points)
                if (Math.Abs(p.X) > Big / 4 || Math.Abs(p.Y) > Big / 4 || Math.Abs(p.Z) > Big / 4) return new List<Face>();
        return faces;
    }

    private static Side Turned(Side s) =>
        new() { Normal = s.Normal * -1, Dist = -s.Dist, Texture = s.Texture, U = s.U, V = s.V, OffU = s.OffU, OffV = s.OffV };

    private static List<V3> Square(V3 n, double d)
    {
        V3 up = Math.Abs(n.Z) > 0.7 ? new V3(1, 0, 0) : new V3(0, 0, 1);
        V3 a = V3.Cross(up, n).Unit, b = V3.Cross(n, a);
        V3 o = n * d;
        a *= Big;
        b *= Big;
        // Counter-clockwise seen from outside (the map's axes are right-handed).
        return new List<V3> { o - a - b, o + a - b, o + a + b, o - a + b };
    }

    /// <summary>Keeps what lies behind the plane.</summary>
    private static List<V3> Clip(List<V3> poly, V3 n, double d)
    {
        var r = new List<V3>(poly.Count + 2);
        for (int i = 0; i < poly.Count; i++)
        {
            V3 p = poly[i], q = poly[(i + 1) % poly.Count];
            double dp = V3.Dot(n, p) - d, dq = V3.Dot(n, q) - d;
            if (dp <= 1e-6) r.Add(p);
            if ((dp > 1e-6 && dq < -1e-6) || (dp < -1e-6 && dq > 1e-6)) r.Add(p + (q - p) * (dp / (dp - dq)));
        }
        return r;
    }

    /// <summary>Corners meant to be on whole units are put there (no hairline gaps), corners in one spot become one.</summary>
    private static void Tidy(List<V3> poly)
    {
        for (int i = 0; i < poly.Count; i++) poly[i] = new V3(Snap(poly[i].X), Snap(poly[i].Y), Snap(poly[i].Z));
        for (int i = poly.Count - 1; i >= 0 && poly.Count > 0; i--)
            if (poly.Count > 1 && (poly[i] - poly[(i + 1) % poly.Count]).Length < Near) poly.RemoveAt(i);
    }

    private static double Snap(double v)
    {
        double r = Math.Round(v);
        return Math.Abs(v - r) < Near ? r : v;
    }
}
