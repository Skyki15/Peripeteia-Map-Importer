using System;
using System.Collections.Generic;

namespace MapImporter;

/// <summary>
/// Where a door hangs and how it moves, worked out from its brushes and keys. The game wants a door's own x axis to point
/// through the doorway (NPCs open it when they walk that way), and turns it around the spot it hangs from.
/// </summary>
internal sealed class DoorShape
{
    /// <summary>A solid part of the door in its own directions: a box, or the corners and triangles of anything else.</summary>
    public sealed class Part
    {
        public float[] Middle, Size;
        public List<float> Points;
        public List<int> Triangles;
        public bool IsBox => Size is not null;
    }

    public float[] At;
    /// <summary>Degrees it's turned to the right of the game's directions.</summary>
    public float Yaw;
    public bool Slides;
    /// <summary>Degrees it turns while it opens, or the way it slides, in metres.</summary>
    public float Angle;
    public float[] Way = { 0, 0, 0 };
    /// <summary>How much of its way it does in a second (1: all of it).</summary>
    public float Speed;
    public readonly List<Part> Parts = new();
    /// <summary>The whole door in its own directions.</summary>
    public float[] Min = { float.MaxValue, float.MaxValue, float.MaxValue }, Max = { float.MinValue, float.MinValue, float.MinValue };

    private double _sin, _cos;

    public static DoorShape Of(Entity e, double units)
    {
        var d = new DoorShape { Slides = !e.Class.Equals("func_door_rotating", StringComparison.OrdinalIgnoreCase) };
        var solid = new List<List<Face>>();
        double[] hinge = null;
        foreach (var b in e.Brushes)
        {
            var faces = Geometry.Faces(b);
            if (faces.Count == 0) continue;
            if (!Mesher.IsOrigin(b)) { solid.Add(faces); continue; }
            hinge = Middle(faces, units);
        }
        if (solid.Count == 0) return null;
        // Hammer writes a door's hinge as its origin, TrenchBroom has none for things made of brushes.
        if (hinge is null && e.Nums("origin", 3) is not null)
        {
            var o = Mesher.Place(e.Origin, units);
            hinge = new double[] { o[0], o[1], o[2] };
        }

        // Its big sides face the way through it.
        var sides = new List<(double x, double z, double area)>();
        foreach (var faces in solid)
            foreach (var f in faces)
            {
                var n = Mesher.Dir(f.Side.Normal);
                if (Math.Abs(n[1]) > 0.3) continue;
                double l = Math.Sqrt(n[0] * n[0] + n[2] * n[2]), x = n[0] / l, z = n[2] / l, area = Size(f);
                int same = sides.FindIndex(s => Math.Abs(s.x * x + s.z * z) > 0.999);
                if (same < 0) sides.Add((x, z, area));
                else sides[same] = (sides[same].x, sides[same].z, sides[same].area + area);
            }
        var (tx, tz) = (1.0, 0.0);
        double most = 0;
        foreach (var s in sides)
            if (s.area > most * 1.001) { most = s.area; (tx, tz) = (s.x, s.z); }
        // Always the same one of the two sides, so that "one end" is the same end however the door was drawn.
        if (tx < -1e-6 || Math.Abs(tx) <= 1e-6 && tz < 0) (tx, tz) = (-tx, -tz);
        d._cos = tx;
        d._sin = -tz;
        d.Yaw = (float)(Math.Atan2(d._sin, d._cos) * 180 / Math.PI);

        // Measured around the map's middle first, then around the place it hangs from.
        d.At = new float[] { 0, 0, 0 };
        d.Measure(solid, units);
        double lx = (d.Min[0] + d.Max[0]) / 2, ly = d.Min[1], lz = d.Slides ? (d.Min[2] + d.Max[2]) / 2 : e.Num("hinge", 0) != 0 ? d.Max[2] : d.Min[2];
        double wide = d.Max[2] - d.Min[2], high = d.Max[1] - d.Min[1];
        d.At = !d.Slides && hinge is not null
            ? new[] { (float)hinge[0], (float)ly, (float)hinge[2] }
            : new[] { (float)(lx * d._cos + lz * d._sin), (float)ly, (float)(-lx * d._sin + lz * d._cos) };
        d.Measure(solid, units);

        double speed = Math.Abs(e.Num("speed", 0)), far = e.Num("distance", 0);
        if (d.Slides)
        {
            int way = (int)e.Num("direction", 0);
            // Its own size, but a little of it stays to be seen.
            double much = far != 0 ? far / units : Math.Max(0.05, (way >= 2 ? high : wide) - 4 / units);
            double side = way == 1 ? -much : much;
            d.Way = way == 2 ? new[] { 0f, (float)much, 0f } : way == 3 ? new[] { 0f, (float)-much, 0f }
                : new[] { (float)(d._sin * side), 0f, (float)(d._cos * side) };
            d.Speed = (float)((speed > 0 ? speed : 64) / units / Math.Abs(much));
        }
        else
        {
            d.Angle = (float)(far != 0 ? far : 90);
            d.Speed = (float)((speed > 0 ? speed : 90) / Math.Abs(d.Angle));
        }
        return d;
    }

    /// <summary>A point of the map in the door's own directions, seen from where it hangs.</summary>
    private double[] Own(double x, double y, double z)
    {
        x -= At[0];
        z -= At[2];
        return new[] { x * _cos - z * _sin, y - At[1], x * _sin + z * _cos };
    }

    private void Measure(List<List<Face>> solid, double units)
    {
        Parts.Clear();
        Min = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
        Max = new[] { float.MinValue, float.MinValue, float.MinValue };
        foreach (var faces in solid)
        {
            var part = new Part { Points = new(), Triangles = new() };
            var low = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
            var high = new[] { float.MinValue, float.MinValue, float.MinValue };
            bool box = faces.Count == 6;
            foreach (var f in faces)
            {
                var n = Mesher.Dir(f.Side.Normal);
                var own = new[] { n[0] * _cos - n[2] * _sin, n[1], n[0] * _sin + n[2] * _cos };
                box &= Math.Abs(own[0]) > 0.9999 || Math.Abs(own[1]) > 0.9999 || Math.Abs(own[2]) > 0.9999;
                int first = part.Points.Count / 3;
                foreach (var p in f.Points)
                {
                    var w = Mesher.Place(p, units);
                    var q = Own(w[0], w[1], w[2]);
                    for (int i = 0; i < 3; i++)
                    {
                        part.Points.Add((float)q[i]);
                        low[i] = Math.Min(low[i], (float)q[i]);
                        high[i] = Math.Max(high[i], (float)q[i]);
                    }
                }
                for (int i = 1; i + 1 < f.Points.Count; i++) part.Triangles.AddRange(new[] { first, first + i + 1, first + i });
            }
            for (int i = 0; i < 3; i++)
            {
                Min[i] = Math.Min(Min[i], low[i]);
                Max[i] = Math.Max(Max[i], high[i]);
            }
            if (box)
            {
                part.Middle = new[] { (low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2 };
                part.Size = new[] { high[0] - low[0], high[1] - low[1], high[2] - low[2] };
            }
            Parts.Add(part);
        }
    }

    /// <summary>Puts a piece of the map into the door's own directions.</summary>
    public void Turn(Piece p)
    {
        for (int i = 0; i < p.Corners; i++)
        {
            var q = Own(p.Points[i * 3], p.Points[i * 3 + 1], p.Points[i * 3 + 2]);
            for (int k = 0; k < 3; k++) p.Points[i * 3 + k] = (float)q[k];
            Around(p.Normals, i * 3);
            Around(p.Tangents, i * 4);
        }
    }

    private void Around(List<float> v, int at)
    {
        double x = v[at], z = v[at + 2];
        v[at] = (float)(x * _cos - z * _sin);
        v[at + 2] = (float)(x * _sin + z * _cos);
    }

    private static double[] Middle(List<Face> faces, double units)
    {
        var low = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
        var high = new[] { double.MinValue, double.MinValue, double.MinValue };
        foreach (var f in faces)
            foreach (var p in f.Points)
            {
                var w = Mesher.Place(p, units);
                for (int i = 0; i < 3; i++) { low[i] = Math.Min(low[i], w[i]); high[i] = Math.Max(high[i], w[i]); }
            }
        return new[] { (low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2 };
    }

    private static double Size(Face f)
    {
        var sum = new V3(0, 0, 0);
        for (int i = 1; i + 1 < f.Points.Count; i++) sum += V3.Cross(f.Points[i] - f.Points[0], f.Points[i + 1] - f.Points[0]);
        return sum.Length / 2;
    }
}
