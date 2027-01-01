using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MapImporter;

/// <summary>How a lift was when the game was saved.</summary>
internal sealed class LiftKept
{
    public float At, Back = -1f;
    public int To;
    public bool Up;
}

/// <summary>How a door, button or trigger was when the game was saved.</summary>
internal sealed class PartKept
{
    public bool Open, Locked, Closing; // doors
    public bool Done, Inside;
    /// <summary>Seconds until it goes off (negative: it isn't about to), and until it can be used again.</summary>
    public float Fire = -1f, Next;
}

/// <summary>What became of an NPC or item of the map.</summary>
internal enum Fate
{
    /// <summary>It's in the game's own save, under its number.</summary>
    Saved,
    /// <summary>It's gone.</summary>
    Gone,
    /// <summary>The game can't save this one: it's put where the map has it.</summary>
    Again
}

/// <summary>
/// What the mod itself remembers of a saved map, next to the game's own save, which knows her, the NPCs and the items,
/// but not the map's doors, buttons and triggers, nor which NPC walks which way. Everything goes by its place in the
/// map, so a save still fits after something else in the map was changed.
/// </summary>
internal sealed class Kept
{
    private const string First = "Map Importer save 1";

    /// <summary>Where she was (null: not known).</summary>
    public float[] At;
    public readonly Dictionary<string, PartKept> Parts = new();
    public readonly Dictionary<string, (Fate Fate, int Id)> Things = new();
    /// <summary>Where the furniture stands and how it's turned: three numbers and four.</summary>
    public readonly Dictionary<string, float[]> Places = new();
    /// <summary>NPCs that weren't hostile in the map, but have turned on her since.</summary>
    public readonly HashSet<string> Angry = new();
    /// <summary>The talks she has heard, by their names.</summary>
    public readonly HashSet<string> Heard = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The songs that were set off and still last, the one to be heard last.</summary>
    public readonly List<string> Songs = new();
    /// <summary>The sounds that go on and on: 0 is off, else which of its songs is on.</summary>
    public readonly Dictionary<string, int> Sounds = new();
    /// <summary>Where the lifts are and go to, and which lamps that can be switched are on.</summary>
    public readonly Dictionary<string, LiftKept> Lifts = new();
    public readonly Dictionary<string, bool> Lamps = new();
    /// <summary>The names that were set off, in that order: her journal follows from them.</summary>
    public readonly List<string> Happened = new();
    /// <summary>The names whose NPCs are all dead and whose items are all taken, and the items she has taken so far.</summary>
    public readonly HashSet<string> Over = new(StringComparer.OrdinalIgnoreCase), Taken = new();
    /// <summary>The items among them that are used up, and those she has given to somebody.</summary>
    public readonly HashSet<string> Spent = new(), Given = new();
    /// <summary>The papers she has read, in that order.</summary>
    public readonly List<string> Notes = new();

    /// <summary>The containers and shops: was each opened yet, and the numbers of the items in it.</summary>
    public readonly Dictionary<string, (bool Opened, List<int> Items)> Boxes = new();
    /// <summary>What can be hacked: is she in, and how many tries she has left.</summary>
    public readonly Dictionary<string, (bool Open, int Tries)> Hacks = new();
    /// <summary>The windows that were hit: how many more hits they take, 0 if they are broken.</summary>
    public readonly Dictionary<string, int> Panes = new();

    /// <summary>
    /// A name for everything in the map, from what it is and where. Two of the same in the same place get a number, in
    /// the order the map has them.
    /// </summary>
    public static Dictionary<T, string> Names<T>(IEnumerable<T> all, Func<T, (string What, float X, float Y, float Z)> of) where T : class
    {
        var names = new Dictionary<T, string>(ReferenceEqualityComparer.Instance);
        var seen = new Dictionary<string, int>();
        foreach (var t in all)
        {
            var (what, x, y, z) = of(t);
            string name = string.Join(' ', what.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Append(Text(x)).Append(Text(y)).Append(Text(z)));
            seen[name] = seen.TryGetValue(name, out int n) ? ++n : n = 1;
            names[t] = n == 1 ? name : $"{name} #{n}";
        }
        return names;
    }

    private static string Text(float f)
    {
        double r = Math.Round(f, 2);
        return (r == 0 ? 0 : r).ToString("0.##", CultureInfo.InvariantCulture); // no "-0"
    }

    public string Write()
    {
        var lines = new List<string> { First };
        if (At is not null) lines.Add("at\t" + string.Join('\t', At.Select(Text)));
        static string Yes(bool b) => b ? "1" : "0";
        static string Exact(float f) => f.ToString("R", CultureInfo.InvariantCulture);
        foreach (var (name, p) in Parts)
            lines.Add(string.Join('\t', "part", name, Yes(p.Open), Yes(p.Locked), Yes(p.Closing), Yes(p.Done), Yes(p.Inside), Text(p.Fire), Text(p.Next)));
        foreach (var (name, (fate, id)) in Things)
            lines.Add(string.Join('\t', "thing", name, fate, id.ToString(CultureInfo.InvariantCulture)));
        foreach (var name in Angry) lines.Add("angry\t" + name);
        foreach (var name in Heard) lines.Add("heard\t" + name);
        foreach (var name in Songs) lines.Add("song\t" + name);
        foreach (var (name, on) in Sounds) lines.Add(string.Join('\t', "sound", name, on.ToString(CultureInfo.InvariantCulture)));
        foreach (var (name, l) in Lifts)
            lines.Add(string.Join('\t', "lift", name, Exact(l.At), l.To.ToString(CultureInfo.InvariantCulture), Yes(l.Up), Text(l.Back)));
        foreach (var (name, on) in Lamps) lines.Add(string.Join('\t', "lamp", name, Yes(on)));
        foreach (var name in Happened) lines.Add("happened\t" + name);
        foreach (var name in Over) lines.Add("over\t" + name);
        foreach (var name in Taken) lines.Add("taken\t" + name);
        foreach (var name in Spent) lines.Add("spent\t" + name);
        foreach (var name in Given) lines.Add("given\t" + name);
        foreach (var name in Notes) lines.Add("note\t" + name);
        foreach (var (name, place) in Places)
            lines.Add(string.Join('\t', new[] { "place", name }.Concat(place.Select(Exact))));
        foreach (var (name, (opened, items)) in Boxes)
            lines.Add(string.Join('\t', "box", name, Yes(opened), string.Join(' ', items.Select(i => i.ToString(CultureInfo.InvariantCulture)))));
        foreach (var (name, (open, tries)) in Hacks)
            lines.Add(string.Join('\t', "hack", name, Yes(open), tries.ToString(CultureInfo.InvariantCulture)));
        foreach (var (name, left) in Panes) lines.Add(string.Join('\t', "pane", name, left.ToString(CultureInfo.InvariantCulture)));
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>Null if this isn't such a file. Lines that make no sense are left out.</summary>
    public static Kept Read(string text)
    {
        var lines = text.Split('\n');
        if (lines[0].Trim() != First) return null;
        var k = new Kept();
        foreach (var line in lines.Skip(1))
        {
            var p = line.TrimEnd('\r').Split('\t');
            float F(int i) => float.Parse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture);
            try
            {
                if (p[0] == "at") k.At = new[] { F(1), F(2), F(3) };
                else if (p[0] == "part")
                    k.Parts[p[1]] = new PartKept { Open = p[2] == "1", Locked = p[3] == "1", Closing = p[4] == "1", Done = p[5] == "1", Inside = p[6] == "1", Fire = F(7), Next = F(8) };
                else if (p[0] == "angry") k.Angry.Add(p[1]);
                else if (p[0] == "heard") k.Heard.Add(p[1]);
                else if (p[0] == "song") k.Songs.Add(p[1]);
                else if (p[0] == "lift") k.Lifts[p[1]] = new LiftKept { At = F(2), To = int.Parse(p[3], CultureInfo.InvariantCulture), Up = p[4] == "1", Back = F(5) };
                else if (p[0] == "lamp") k.Lamps[p[1]] = p[2] == "1";
                else if (p[0] == "happened") k.Happened.Add(p[1]);
                else if (p[0] == "over") k.Over.Add(p[1]);
                else if (p[0] == "taken") k.Taken.Add(p[1]);
                else if (p[0] == "spent") k.Spent.Add(p[1]);
                else if (p[0] == "given") k.Given.Add(p[1]);
                else if (p[0] == "note") k.Notes.Add(p[1]);
                else if (p[0] == "place" && p.Length == 9) k.Places[p[1]] = p.Skip(2).Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                else if (p[0] == "box") k.Boxes[p[1]] = (p[2] == "1", p[3].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(i => int.Parse(i, CultureInfo.InvariantCulture)).ToList());
                else if (p[0] == "hack") k.Hacks[p[1]] = (p[2] == "1", int.Parse(p[3], CultureInfo.InvariantCulture));
                else if (p[0] == "pane") k.Panes[p[1]] = int.Parse(p[2], CultureInfo.InvariantCulture);
                else if (p[0] == "sound") k.Sounds[p[1]] = int.Parse(p[2], CultureInfo.InvariantCulture);
                else if (p[0] == "thing" && Enum.TryParse(p[2], out Fate fate)) k.Things[p[1]] = (fate, int.Parse(p[3], CultureInfo.InvariantCulture));
            }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or OverflowException) { }
        }
        return k;
    }

    /// <summary>The folder a map's saves are in, from where the map lies in the Maps folder.</summary>
    public static string Folder(string saves, string maps, string map)
    {
        string own = System.IO.Path.GetRelativePath(maps, map).Replace('\\', '/').Replace("/", " - ");
        // The game puts the name of a save right behind this, so it ends in a slash, like the game's own.
        return saves.Replace('\\', '/').TrimEnd('/') + "/" + own + "/";
    }
}
