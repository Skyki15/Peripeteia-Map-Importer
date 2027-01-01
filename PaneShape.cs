using System;
using System.Collections.Generic;
using System.Linq;

namespace MapImporter;

/// <summary>Panes of glass out of a model's triangles: a model often has all its windows in one piece.</summary>
internal static class PaneShape
{
    /// <summary>One pane: its corners around its own middle, and where that is.</summary>
    public sealed class Cut
    {
        public readonly List<float> Points = new(), Normals = new(), Uvs = new();
        public readonly List<int> Triangles = new();
        public float[] Middle;
    }

    /// <summary>Is a picture one of glass? It is if a good part of it is neither solid nor a hole.</summary>
    public static bool Faint(IReadOnlyCollection<byte> covers) => covers.Count > 0 && covers.Count(a => a is > 8 and < 240) >= covers.Count / 4f;

    private static (float, float, float) Spot(IReadOnlyList<float> points, int corner) => (points[corner * 3], points[corner * 3 + 1], points[corner * 3 + 2]);

    /// <summary>Takes apart what doesn't touch. Two corners in the same place are one, whatever their normals are.</summary>
    public static List<Cut> Apart(IReadOnlyList<float> points, IReadOnlyList<float> normals, IReadOnlyList<float> uvs, IReadOnlyList<int> triangles)
    {
        var spots = new Dictionary<(float, float, float), int>();
        var of = new int[points.Count / 3];
        var up = new List<int>();
        for (int i = 0; i < of.Length; i++)
        {
            var at = Spot(points, i);
            if (!spots.TryGetValue(at, out int n))
            {
                spots[at] = n = up.Count;
                up.Add(n);
            }
            of[i] = n;
        }
        int Top(int n)
        {
            while (up[n] != n) n = up[n] = up[up[n]];
            return n;
        }
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            int a = Top(of[triangles[i]]);
            up[Top(of[triangles[i + 1]])] = a;
            up[Top(of[triangles[i + 2]])] = a;
        }

        var cuts = new Dictionary<int, (Cut Cut, Dictionary<int, int> Own)>();
        var order = new List<Cut>();
        for (int i = 0; i + 2 < triangles.Count; i += 3)
        {
            int top = Top(of[triangles[i]]);
            if (!cuts.TryGetValue(top, out var c))
            {
                cuts[top] = c = (new Cut(), new Dictionary<int, int>());
                order.Add(c.Cut);
            }
            for (int k = 0; k < 3; k++)
            {
                int v = triangles[i + k];
                if (!c.Own.TryGetValue(v, out int mine))
                {
                    c.Own[v] = mine = c.Cut.Points.Count / 3;
                    for (int j = 0; j < 3; j++) { c.Cut.Points.Add(points[v * 3 + j]); c.Cut.Normals.Add(normals[v * 3 + j]); }
                    for (int j = 0; j < 2; j++) c.Cut.Uvs.Add(uvs[v * 2 + j]);
                }
                c.Cut.Triangles.Add(mine);
            }
        }
        foreach (var c in order)
        {
            c.Middle = Middle(c.Points);
            Around(c.Points, c.Middle);
        }
        return order;
    }

    /// <summary>
    /// Is a picture see-through enough anywhere to have a hole there? In a smaller copy of it, a small hole has run into
    /// what is around it: there, everything counts that isn't quite solid.
    /// </summary>
    public static bool Pierced(byte[] alphas, bool smaller, float cutoff)
    {
        float least = smaller ? 250f : cutoff * 255f;
        foreach (byte a in alphas)
            if (a < least) return true;
        return false;
    }

    /// <summary>The middle of the room these corners take.</summary>
    public static float[] Middle(IReadOnlyList<float> points)
    {
        var mid = new float[3];
        for (int j = 0; j < 3; j++)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (int i = j; i < points.Count; i += 3) { min = Math.Min(min, points[i]); max = Math.Max(max, points[i]); }
            mid[j] = points.Count == 0 ? 0f : (min + max) / 2f;
        }
        return mid;
    }

    public static void Around(List<float> points, float[] middle)
    {
        for (int i = 0; i < points.Count; i++) points[i] -= middle[i % 3];
    }

    /// <summary>Does it have a front and a back of its own? A flat one without thickness has to get its back from us.</summary>
    public static bool Closed(IReadOnlyList<float> points, IReadOnlyList<int> triangles)
    {
        // Around a body, each edge is walked once in each direction.
        var edges = new Dictionary<((float, float, float), (float, float, float)), int>();
        for (int i = 0; i + 2 < triangles.Count; i += 3)
            for (int k = 0; k < 3; k++)
            {
                var (a, b) = (Spot(points, triangles[i + k]), Spot(points, triangles[i + (k + 1) % 3]));
                if (edges.TryGetValue((b, a), out int back) && back > 0) { edges[(b, a)] = back - 1; continue; }
                edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
            }
        return edges.Count > 0 && edges.Values.All(n => n == 0);
    }
}
