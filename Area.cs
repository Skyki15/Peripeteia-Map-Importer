using System;
using System.Collections.Generic;

namespace MapImporter;

/// <summary>
/// The space inside the brushes of one entity (a ladder, water, a trigger), in the game's metres and directions. Every
/// brush is kept as its planes, so slanted ones are exact too.
/// </summary>
internal sealed class Area
{
    private sealed class Body
    {
        public readonly List<float[]> Planes = new(); // nx ny nz d: outside is where n.p > d
        public float[] Min = { float.MaxValue, float.MaxValue, float.MaxValue }, Max = { float.MinValue, float.MinValue, float.MinValue };
    }

    private readonly List<Body> _bodies = new();

    public float[] Min { get; } = { float.MaxValue, float.MaxValue, float.MaxValue };
    public float[] Max { get; } = { float.MinValue, float.MinValue, float.MinValue };
    public bool Empty => _bodies.Count == 0;
    public float[] Middle => new[] { (Min[0] + Max[0]) / 2, (Min[1] + Max[1]) / 2, (Min[2] + Max[2]) / 2 };

    public static Area Of(Entity e, double unitsPerMetre)
    {
        var a = new Area();
        foreach (var b in e.Brushes)
        {
            if (Mesher.IsOrigin(b)) continue;
            var faces = Geometry.Faces(b);
            if (faces.Count == 0) continue;
            var body = new Body();
            foreach (var f in faces)
            {
                var n = Mesher.Dir(f.Side.Normal);
                body.Planes.Add(new[] { (float)n[0], (float)n[1], (float)n[2], (float)(f.Side.Dist / unitsPerMetre) });
                foreach (var p in f.Points)
                {
                    var q = Mesher.Place(p, unitsPerMetre);
                    for (int i = 0; i < 3; i++)
                    {
                        body.Min[i] = Math.Min(body.Min[i], q[i]);
                        body.Max[i] = Math.Max(body.Max[i], q[i]);
                    }
                }
            }
            for (int i = 0; i < 3; i++)
            {
                a.Min[i] = Math.Min(a.Min[i], body.Min[i]);
                a.Max[i] = Math.Max(a.Max[i], body.Max[i]);
            }
            a._bodies.Add(body);
        }
        return a;
    }

    private static float Out(float[] p, float x, float y, float z) => p[0] * x + p[1] * y + p[2] * z - p[3];

    /// <summary>Whether a point is inside, or no further out than <paramref name="margin"/>.</summary>
    public bool Holds(float x, float y, float z, float margin = 0f)
    {
        foreach (var b in _bodies)
        {
            bool inside = true;
            foreach (var p in b.Planes)
                if (Out(p, x, y, z) > margin) { inside = false; break; }
            if (inside) return true;
        }
        return false;
    }

    /// <summary>Whether somebody standing there (from the feet to the head) touches it.</summary>
    public bool Touches(float x, float feet, float head, float z, float radius)
    {
        foreach (var b in _bodies)
        {
            if (head < b.Min[1] || feet > b.Max[1]) continue;
            float y = Math.Clamp((feet + head) / 2, Math.Max(feet, b.Min[1]), Math.Min(head, b.Max[1]));
            bool inside = true;
            foreach (var p in b.Planes)
                if (Out(p, x, y, z) > (Math.Abs(p[1]) > 0.99f ? 0.01f : radius)) { inside = false; break; }
            if (inside) return true;
        }
        return false;
    }

    /// <summary>
    /// The side of it somebody stands at who is no further away than <paramref name="reach"/>: which way it is from there
    /// (nowhere, if they stand in the middle of it), how far, and where it ends above and below. Standing off its corner
    /// doesn't count: only what is in front of a side, or a little past its edge.
    /// </summary>
    public bool Beside(float x, float feet, float head, float z, float reach, float over, out float tx, out float tz, out float gap, out float top, out float bottom)
    {
        tx = tz = top = bottom = 0;
        gap = float.MaxValue;
        foreach (var b in _bodies)
        {
            if (head < b.Min[1] || feet > b.Max[1] + over) continue;
            float y = Math.Clamp((feet + head) / 2, b.Min[1], b.Max[1]);
            float most = float.MinValue, next = float.MinValue, nx = 0, nz = 0;
            foreach (var p in b.Planes)
            {
                float flat = (float)Math.Sqrt(p[0] * p[0] + p[2] * p[2]);
                if (flat < 0.7f) continue; // its top and bottom
                float d = Out(p, x, y, z) / flat;
                next = Math.Max(next, Math.Min(d, most));
                if (d <= most) continue;
                most = d;
                nx = p[0] / flat;
                nz = p[2] / flat;
            }
            if (most > reach || next > 0.2f || most >= gap) continue;
            gap = most;
            tx = -nx;
            tz = -nz;
            top = b.Max[1];
            bottom = b.Min[1];
        }
        return gap < float.MaxValue;
    }

    /// <summary>
    /// The highest place to stand between two heights, for somebody of this width: under their middle or anywhere under
    /// the edge of their feet.
    /// </summary>
    public bool Floor(float x, float z, float radius, float least, float most, out float top)
    {
        top = float.MinValue;
        foreach (var (px, pz) in Around(x, z, radius))
            foreach (var b in _bodies)
                if (Between(b, px, pz, out _, out float high) && high >= least && high <= most) top = Math.Max(top, high);
        return top > float.MinValue;
    }

    /// <summary>The lowest underside above a height, for somebody of this width.</summary>
    public bool Roof(float x, float z, float radius, float least, out float under)
    {
        under = float.MaxValue;
        foreach (var (px, pz) in Around(x, z, radius))
            foreach (var b in _bodies)
                if (Between(b, px, pz, out float low, out _) && low >= least) under = Math.Min(under, low);
        return under < float.MaxValue;
    }

    /// <summary>Somebody's middle, and eight places around it.</summary>
    private static IEnumerable<(float, float)> Around(float x, float z, float radius)
    {
        yield return (x, z);
        for (int i = 0; i < 8; i++)
            yield return (x + radius * 0.9f * (float)Math.Cos(i * Math.PI / 4), z + radius * 0.9f * (float)Math.Sin(i * Math.PI / 4));
    }

    /// <summary>Where a brush begins and ends above a point.</summary>
    private static bool Between(Body b, float x, float z, out float low, out float high)
    {
        low = float.MinValue;
        high = float.MaxValue;
        foreach (var p in b.Planes)
        {
            float side = p[0] * x + p[2] * z - p[3];
            if (Math.Abs(p[1]) < 1e-4f)
            {
                if (side > 0) return false;
            }
            else if (p[1] > 0) high = Math.Min(high, -side / p[1]);
            else low = Math.Max(low, -side / p[1]);
        }
        return low < high;
    }

    /// <summary>The top of it above or below a point, if somebody from the feet to the head there is in it or right above it.</summary>
    public bool Surface(float x, float feet, float head, float z, out float top)
    {
        top = float.MinValue;
        foreach (var b in _bodies)
            if (Between(b, x, z, out float low, out float high) && feet < high + 1f && head > low) top = Math.Max(top, high);
        return top > float.MinValue;
    }
}
