using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace MapImporter;

/// <summary>
/// Bullets and steps leave marks on dirt and grass, and the game's are orange: its own dirt is desert sand. In a custom
/// map each takes the colour of the ground it is on.
/// </summary>
internal static class Marks
{
    private const string Effect = "SandHole", Steps = "SandHoleFootstep"; // the game's marks in dirt and grass
    private const string AroundSlot = "Color_d5622e15ddd242ac8099332ee824d755", InsideSlot = AroundSlot + "_1"; // "Albedo Color" and "Hole Color"

    private sealed class Ground
    {
        public string Name;
        public float[] Colour;
        public float Size;
        public Material Shot, Step;
    }

    private enum Kind { Other, Shot, Step }

    private static readonly Dictionary<IntPtr, Ground> Grounds = new(); // by the wall's material
    private static readonly Dictionary<IntPtr, Kind> Kinds = new(); // the game's stores of effects
    private static readonly Dictionary<IntPtr, (DecalProjector Mark, Material Own)> Lent = new(); // the marks that wear a colour of ours, and what they wore before
    private static Ground _most;
    private static bool _toldShot, _toldStep, _toldGone;

    /// <summary>
    /// The map is over. The game keeps its marks for the next level, the story's too: they get their own material back
    /// before ours are thrown away, or they would be invisible there.
    /// </summary>
    public static void Clear()
    {
        Util.Try("Giving the marks their own colour back", () =>
        {
            foreach (var (mark, own) in Lent.Values)
                if (Util.Alive(mark) && Util.Alive(own)) mark.material = own;
            if (Lent.Count > 0) Plugin.L.LogInfo($"{Lent.Count} marks of bullets and steps have the game's own colour again.");
        });
        Lent.Clear();
        Grounds.Clear();
        Kinds.Clear();
        _most = null;
        _toldShot = _toldStep = _toldGone = false;
    }

    /// <summary>The map's walls are read: what colour those of dirt and grass have.</summary>
    public static void Note(IEnumerable<Wall> walls)
    {
        int dirt = Array.IndexOf(Stuff.Names, "dirt"), grass = Array.IndexOf(Stuff.Names, "grass");
        foreach (var w in walls)
        {
            if ((w.Surface & Surface.Solid) == 0 || !Util.Alive(w.Material)) continue;
            int s = Stuff.Of(w.Material.name);
            if (s != dirt && s != grass) continue;
            if (!Grounds.TryGetValue(w.Material.Pointer, out var g))
            {
                var colour = ColourOf(w.Material);
                if (colour is null) continue;
                Grounds[w.Material.Pointer] = g = new Ground { Name = w.Material.name, Colour = colour };
            }
            var size = w.Room.size;
            g.Size += size.x * size.z;
            if (_most is null || g.Size > _most.Size) _most = g;
        }
        foreach (var g in Grounds.Values)
            Plugin.L.LogInfo($"Marks in '{g.Name}' take its colour ({Byte(g.Colour[0])} {Byte(g.Colour[1])} {Byte(g.Colour[2])}).");
    }

    private static int Byte(float light) => (int)MathF.Round(MarkColour.Seen(light) * 255f);

    /// <summary>The game has put an effect somewhere (EffectPoolManager.next): if it is one of these marks, colour it.</summary>
    public static void Placed(EffectPoolManager store)
    {
        if (_most is null) return;
        if (!Kinds.TryGetValue(store.Pointer, out var kind))
        {
            var from = store.baseEffect;
            string name = Util.Alive(from) ? from.name : "";
            kind = name.StartsWith(Steps, StringComparison.Ordinal) ? Kind.Step : name.StartsWith(Effect, StringComparison.Ordinal) ? Kind.Shot : Kind.Other;
            Kinds[store.Pointer] = kind;
        }
        if (kind == Kind.Other) return;
        var trick = store.lastProjtr;
        var mark = Util.Alive(trick) ? trick.attachedP : null;
        if (!Util.Alive(mark)) return;

        // The game uses the same few marks over and over, and sometimes a part of one is gone.
        var at = store.t;
        if (!Util.Alive(at)) { Gone("its place"); return; }
        var own = mark.material;
        if (!Util.Alive(own)) Gone("its material");

        bool step = kind == Kind.Step;
        // The mark itself is where the bullet or the foot was. What paints it hangs 45 m above that and looks at it.
        var down = mark.transform.forward;
        bool found = Physics.Raycast(at.position - down * 0.3f, down, out RaycastHit hit, 1.5f, 1, QueryTriggerInteraction.Ignore);
        var under = found ? hit.collider : null;
        if (found && !Util.Alive(under)) Gone("what it's on");
        var on = Util.Alive(under) ? under.GetComponent<MeshRenderer>() : null;
        var look = Util.Alive(on) ? on.sharedMaterial : null;
        bool known = Grounds.TryGetValue(Util.Alive(look) ? look.Pointer : IntPtr.Zero, out var ground);
        if (!known) ground = _most;

        var paint = Paint(ground, own, step);
        if (paint is null) return;
        if (!Util.Alive(own) || own.Pointer != paint.Pointer)
        {
            if (Util.Alive(own)) Lent.TryAdd(mark.Pointer, (mark, own)); // the first time it's the game's own
            mark.material = paint;
        }
        if (step ? _toldStep : _toldShot) return;
        if (step) _toldStep = true;
        else _toldShot = true;
        Plugin.L.LogInfo($"First mark of a {(step ? "step" : "bullet")}: in '{ground.Name}'{(known ? "" : $", the most common ground (under it: {(Util.Alive(look) ? look.name : Util.Alive(under) ? under.name : "nothing")})")}.");
    }

    private static void Gone(string what)
    {
        if (_toldGone) return;
        _toldGone = true;
        Plugin.L.LogInfo($"A mark without {what}.");
    }

    private static Material Paint(Ground g, Material sand, bool step)
    {
        var have = step ? g.Step : g.Shot;
        if (Util.Alive(have)) return have;
        if (!Util.Alive(sand) || !sand.HasProperty(AroundSlot) || !sand.HasProperty(InsideSlot)) return null;
        var c = MarkColour.For(g.Colour, step);
        var m = Made.Add(new Material(sand) { name = $"Map mark {g.Name}", hideFlags = HideFlags.DontSave });
        m.SetColor(AroundSlot, new Color(c[0], c[1], c[2], sand.GetColor(AroundSlot).a));
        m.SetColor(InsideSlot, new Color(c[0], c[1], c[2], sand.GetColor(InsideSlot).a));
        if (step) g.Step = m;
        else g.Shot = m;
        return m;
    }

    /// <summary>A wall's colour, all of its picture together, as amounts of light. Null if the picture can't be read.</summary>
    private static float[] ColourOf(Material m)
    {
        var tint = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
        double r = 1, g = 1, b = 1;
        var picture = m.HasProperty("_BaseColorMap") ? m.GetTexture("_BaseColorMap")?.TryCast<Texture2D>() : null;
        if (Util.Alive(picture))
        {
            if (!picture.isReadable) return null;
            var px = Looks.Small(picture);
            double all = 0;
            r = g = b = 0;
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                double a = c.a / 255.0;
                r += a * MarkColour.Light(c.r / 255f);
                g += a * MarkColour.Light(c.g / 255f);
                b += a * MarkColour.Light(c.b / 255f);
                all += a;
            }
            if (all <= 0) return null;
            r /= all;
            g /= all;
            b /= all;
        }
        return new[] { (float)r * MarkColour.Light(tint.r), (float)g * MarkColour.Light(tint.g), (float)b * MarkColour.Light(tint.b) };
    }
}
