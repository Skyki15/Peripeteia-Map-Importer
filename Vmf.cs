using System;
using System.Collections.Generic;
using System.Globalization;

namespace MapImporter;

/// <summary>
/// Reads the .vmf files of Hammer and Hammer++ into the same form as a .map: they give their walls as planes too, and
/// the textures on them the way the Valve 220 format does. Only what is written differently is different here.
/// </summary>
internal static class Vmf
{
    /// <summary>The folder our textures are in for Hammer, so that they are found among the game's own.</summary>
    private const string Ours = "peripeteia/";

    /// <summary>A block of the file: a name, "key" "value" lines, and further blocks.</summary>
    private sealed class Node
    {
        public string Name;
        public int Line;
        public readonly List<KeyValuePair<string, string>> Keys = new();
        public readonly List<Node> Blocks = new();

        public bool Is(string name) => Name.Equals(name, StringComparison.OrdinalIgnoreCase);

        public string Text(string key)
        {
            foreach (var k in Keys)
                if (k.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return k.Value;
            return "";
        }
    }

    public static MapFile Parse(string text)
    {
        var map = new MapFile();
        var file = Blocks(text);
        int hidden = 0, terrain = 0;
        foreach (var n in file.Blocks)
        {
            if (n.Is("world") || n.Is("entity")) map.Entities.Add(Read(n, map, ref hidden, ref terrain));
            else if (n.Is("hidden")) hidden += n.Blocks.Count;
        }
        if (map.Entities.Count == 0) throw new MapException("there is nothing in this file, or Hammer didn't make it");
        if (hidden > 0) map.Notes.Add($"{hidden} hidden object(s) left out, as Hammer's own compiler does");
        if (terrain > 0) map.Notes.Add($"{terrain} side(s) shaped as terrain (displacements) shown flat, terrain isn't supported yet");
        return map;
    }

    private static Entity Read(Node n, MapFile map, ref int hidden, ref int terrain)
    {
        var e = new Entity { Line = n.Line };
        foreach (var k in n.Keys) e.Keys[k.Key] = k.Value;
        foreach (var b in n.Blocks)
        {
            if (b.Is("hidden")) hidden += b.Blocks.Count;
            if (!b.Is("solid")) continue;
            var brush = new Brush { Line = b.Line };
            foreach (var s in b.Blocks)
            {
                if (!s.Is("side")) continue;
                if (s.Blocks.Exists(x => x.Is("dispinfo"))) terrain++;
                var side = ReadSide(s, map);
                if (side is not null) brush.Sides.Add(side);
            }
            if (brush.Sides.Count >= 4) e.Brushes.Add(brush);
            else map.Warnings.Add($"line {b.Line}: a block with only {brush.Sides.Count} sides, left out");
        }
        Lamp(e);
        return e;
    }

    private static Side ReadSide(Node n, MapFile map)
    {
        // "plane" "(x y z) (x y z) (x y z)", "uaxis" "[x y z offset] scale"
        var p = Numbers(n.Text("plane"), 9);
        var u = Numbers(n.Text("uaxis"), 5);
        var v = Numbers(n.Text("vaxis"), 5);
        if (p is null || u is null || v is null)
            throw new MapException($"line {n.Line}: a side whose {(p is null ? "plane" : "texture position")} can't be read");
        string texture = n.Text("material").Trim().Replace('\\', '/');
        if (texture.StartsWith(Ours, StringComparison.OrdinalIgnoreCase)) texture = texture.Substring(Ours.Length);

        var s = Side.Through(new V3(p[0], p[1], p[2]), new V3(p[3], p[4], p[5]), new V3(p[6], p[7], p[8]), texture);
        if (s is null)
        {
            map.Warnings.Add($"line {n.Line}: a side whose three points are in one line, left out");
            return null;
        }
        s.U = new V3(u[0], u[1], u[2]);
        s.OffU = u[3];
        s.V = new V3(v[0], v[1], v[2]);
        s.OffV = v[3];
        s.Scale(u[4], v[4]);
        return s;
    }

    /// <summary>Exactly so many numbers, with brackets of any kind around them, or null.</summary>
    private static double[] Numbers(string text, int n)
    {
        var parts = text.Split(new[] { ' ', '\t', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != n) return null;
        var r = new double[n];
        for (int i = 0; i < n; i++)
            if (!Entity.Number(parts[i], out r[i])) return null;
        return r;
    }

    /// <summary>
    /// Lamps as the Source games write them ("_light" "red green blue brightness") become ours. There a white wall is at
    /// its brightest at 100 units from a brightness of 255, here at 0.365 of a lamp's reach (7.5 of the one lux left at
    /// its end). The same goes for their sun: 255 is as bright as a wall gets, which is 7.5 lux here, and our 100 is 12.
    /// </summary>
    private static void Lamp(Entity e)
    {
        bool sun = e.Class.Equals("light_environment", StringComparison.OrdinalIgnoreCase);
        bool lamp = e.Class.Equals("light", StringComparison.OrdinalIgnoreCase) || e.Class.Equals("light_spot", StringComparison.OrdinalIgnoreCase);
        if (!sun && !lamp || e.Has("light")) return;
        var c = e.Nums("_light", 4);
        double bright = c is null ? 200 : Math.Max(0, c[3]);
        if (c is not null) e.Keys["_color"] = Say(c[0]) + " " + Say(c[1]) + " " + Say(c[2]);
        e.Keys["classname"] = sun ? "light_sun" : "light";
        e.Keys["light"] = Say(sun ? bright * 750 / (255 * 12) : 274 * Math.Sqrt(bright / 255));
        if (!sun) return;
        // How far it points down: a number below zero, in a key of its own or first of the three angles.
        double pitch = e.Num("pitch", 0);
        if (pitch == 0) pitch = e.Nums("angles", 3)?[0] ?? 0;
        if (pitch != 0) e.Keys["height"] = Say(Math.Abs(pitch));
    }

    private static string Say(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ the text

    private static Node Blocks(string s)
    {
        var root = new Node { Name = "", Line = 1 };
        var open = new Stack<Node>();
        open.Push(root);
        string word = null; // a name or key that waits for its block or value
        int wordLine = 0, line = 1, i = 0;
        while (true)
        {
            while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == '\uFEFF')) if (s[i++] == '\n') line++;
            if (i >= s.Length) break;
            char c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '{')
            {
                if (word is null) throw new MapException($"line {line}: a block without a name");
                var n = new Node { Name = word, Line = wordLine };
                open.Peek().Blocks.Add(n);
                open.Push(n);
                word = null;
                i++;
                continue;
            }
            if (c == '}')
            {
                if (word is not null) throw new MapException($"line {wordLine}: '{word}' has no value");
                if (open.Count == 1) throw new MapException($"line {line}: a '}}' too many");
                open.Pop();
                i++;
                continue;
            }
            int at = line;
            string t;
            if (c == '"')
            {
                // A backslash is just a character here: "models\door".
                int from = ++i;
                while (i < s.Length && s[i] != '"') if (s[i++] == '\n') line++;
                if (i >= s.Length) throw new MapException($"line {at}: a quote isn't closed");
                t = s.Substring(from, i++ - from);
            }
            else
            {
                int from = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '{' && s[i] != '}' && s[i] != '"') i++;
                t = s.Substring(from, i - from);
            }
            if (word is null) { word = t; wordLine = at; }
            else
            {
                open.Peek().Keys.Add(new KeyValuePair<string, string>(word, t));
                word = null;
            }
        }
        if (open.Count > 1) throw new MapException($"line {open.Peek().Line}: '{open.Peek().Name}' isn't closed");
        if (word is not null) throw new MapException($"line {wordLine}: '{word}' has no value");
        return root;
    }
}
