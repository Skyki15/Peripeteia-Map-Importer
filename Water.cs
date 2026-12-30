using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace MapImporter;

/// <summary>How water looks: its surface drifts, and everything is tinted while her eyes are under it.</summary>
internal static class Water
{
    private static readonly List<Area> Areas = new();
    private static readonly List<Material> Surfaces = new();
    private static Volume _under;

    public static void Clear()
    {
        Areas.Clear();
        Surfaces.Clear();
        _under = null;
    }

    public static void Add(Part p, Transform root)
    {
        Areas.Add(p.Area);
        foreach (var w in p.Walls)
            if (Util.Alive(w.Material) && !Surfaces.Exists(m => m.Pointer == w.Material.Pointer)) Surfaces.Add(w.Material);
        if (_under is null) Util.Try("The look under water", () => _under = Lights.Under(root));
    }

    public static void Tick()
    {
        if (Areas.Count == 0) return;
        float t = Time.time * 0.02f;
        foreach (var m in Surfaces)
            if (Util.Alive(m)) m.SetTextureOffset("_BaseColorMap", new Vector2(t % 1f, t * 0.6f % 1f));
        if (!Util.Alive(_under)) return;
        var cam = Camera.main;
        bool under = false;
        if (Util.Alive(cam))
        {
            var at = cam.transform.position;
            foreach (var a in Areas) under |= a.Holds(at.x, at.y, at.z);
        }
        float want = under ? 1f : 0f;
        if (_under.weight != want) _under.weight = want;
    }
}
