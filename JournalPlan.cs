using System;
using System.Collections.Generic;
using System.Linq;

namespace MapImporter;

/// <summary>Something she writes into her journal.</summary>
internal sealed class JournalEntry
{
    public string Text;
    /// <summary>The name it's written at ("": at the start).</summary>
    public string By;
    /// <summary>Names that must have been set off by then, and names that must not.</summary>
    public string[] Needs, Unless;
    public bool Written;

    private const int Most = 35; // letters the game shows of a longer entry

    /// <summary>The line the game shows for it, which has no room for a second one.</summary>
    public string Short
    {
        get
        {
            int line = Text.IndexOf('\n');
            if (line >= 0 && line <= Most) return Text[..line].TrimEnd() + " [...]";
            return Text.Length <= Most ? Text : Text[..Most] + " [...]";
        }
    }
}

/// <summary>The last words of a story, and where it goes on.</summary>
internal sealed class End
{
    /// <summary>The name that brings it.</summary>
    public string Name;
    public string Title, Text, Map;
    public float Delay;
}

/// <summary>
/// What she writes into her journal in a map, and its endings. As in the game nothing is ever won, failed or crossed off:
/// she writes down what has happened, and that depends on what has happened before. All of it follows from the names that
/// have been set off so far, by buttons, triggers and talks, by dead NPCs and taken items: so a save only has to
/// remember those.
/// </summary>
internal sealed class JournalPlan
{
    public const float Wait = 3f; // seconds until an ending comes, if the map doesn't say

    public readonly List<JournalEntry> Entries = new();
    public readonly List<End> Ends = new();
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names that were set off, in that order. One comes again if she only wrote something the second time.</summary>
    public readonly List<string> Happened = new();
    public bool Has(string name) => _names.Contains(name);

    /// <summary>The ending that is on its way (null: none).</summary>
    public End Due { get; private set; }

    public static bool Is(string c) => c is "journal" or "ending";

    /// <param name="things">What kind of thing it is (journal or ending) and the way to its keys, "" for one it hasn't.</param>
    /// <param name="settable">Is there anything that sets off this name?</param>
    /// <param name="problem">Hears about everything that doesn't fit.</param>
    public static JournalPlan Read(IEnumerable<(string Kind, Func<string, string> Get)> things, Predicate<string> settable, Action<string> problem)
    {
        var plan = new JournalPlan();
        foreach (var (kind, get) in things)
        {
            string name = get("targetname").Trim(), text = Plain(get("text"));
            if (kind == "ending")
            {
                string wait = get("delay").Trim();
                var end = new End { Name = name, Title = Plain(get("title")), Text = text, Map = get("map").Trim(), Delay = Entity.Number(wait, out double d) ? (float)Math.Max(0, d) : Wait };
                if (name.Length == 0) problem("there is an ending without a targetname, so it never comes");
                else if (plan.Ends.Exists(e => Same(e.Name, name))) problem($"there are two endings called '{name}', only the first one counts");
                else
                {
                    if (!settable(name)) problem($"the ending '{name}' never comes, nothing sets it off");
                    plan.Ends.Add(end);
                }
                continue;
            }
            if (text.Length == 0) { problem("there is a journal entry without any text"); continue; }
            var entry = new JournalEntry { Text = text, By = name, Needs = Names(get("needs")), Unless = Names(get("unless")) };
            string what = $"the journal entry \"{entry.Short}\"";
            if (name.Length > 0 && !settable(name)) problem($"{what} waits for '{name}', but nothing sets that off");
            if (name.Length == 0 && entry.Needs.Length + entry.Unless.Length > 0)
            {
                problem($"{what} has no targetname, so it's written at the start, when nothing has happened yet: its needs and unless don't count");
                entry.Needs = entry.Unless = Array.Empty<string>();
            }
            foreach (string n in entry.Needs.Concat(entry.Unless))
                if (!settable(n)) problem($"{what} asks for '{n}', but nothing sets that off");
            plan.Entries.Add(entry);
        }
        return plan;
    }

    /// <summary>The map begins. This and the next two say what she writes now.</summary>
    public List<JournalEntry> Begin() => Write("");

    /// <summary>A name was set off.</summary>
    public List<JournalEntry> Call(string name)
    {
        bool first = _names.Add(name);
        // The first ending stays.
        Due ??= Ends.Find(e => Same(e.Name, name));
        var now = Write(name);
        if (first || now.Count > 0) Happened.Add(name);
        return now;
    }

    /// <summary>As it was in a save: everything she had written, in that order.</summary>
    public List<JournalEntry> Back(IEnumerable<string> happened)
    {
        var all = Begin();
        foreach (var name in happened) all.AddRange(Call(name));
        return all;
    }

    private List<JournalEntry> Write(string name)
    {
        // All of them are looked at before one counts as written: they're about the same moment.
        var now = Entries.FindAll(e => !e.Written && Same(e.By, name) && Array.TrueForAll(e.Needs, Has) && !Array.Exists(e.Unless, Has));
        foreach (var e in now) e.Written = true;
        return now;
    }

    /// <summary>"job; medkit taken"</summary>
    public static string[] Names(string s) => s.Split(';').Select(n => n.Trim()).Where(n => n.Length > 0).ToArray();

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Text as it's written in the editor, where \n stands for a new line.</summary>
    private static string Plain(string s) => s.Trim().Replace("\\n", "\n");
}
