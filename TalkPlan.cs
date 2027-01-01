using System;
using System.Collections.Generic;
using System.Linq;

namespace MapImporter;

/// <summary>Something an NPC says, and what she can answer to it.</summary>
internal sealed class TalkLine
{
    public string Name, Text;
    /// <summary>Name of the doors, NPCs and items it sets off when it's said ("": none).</summary>
    public string SetsOff = "";
    /// <summary>Names that must have been set off or heard before it's said, and names that must not.</summary>
    public string[] Needs = Array.Empty<string>(), Unless = Array.Empty<string>();
    /// <summary>The item she hands over as it's said ("": none). It can't be said while she hasn't got one.</summary>
    public string Takes = "";
    /// <summary>All lines of this name, itself included: what's said under it, depending on what has happened.</summary>
    public List<TalkLine> Ways;
    /// <summary>Never empty: a talk of the game's always waits for her before it ends.</summary>
    public readonly List<TalkAnswer> Answers = new();
}

internal sealed class TalkAnswer
{
    public string Text;
    /// <summary>The line that follows, the first one of that name (null: the talk is over).</summary>
    public TalkLine Next;
    public string SetsOff = "";
    /// <summary>The talk she must have heard, or the name that must have been set off, before this answer shows up ("": it's always there).</summary>
    public string Needs = "";
    /// <summary>With this answer she gives something away.</summary>
    public bool Hands => Next is not null && Next.Ways.TrueForAll(w => w.Takes.Length > 0);
    public bool Choosy => Needs.Length > 0 || Hands;
    /// <summary>The talk ends with it, and what the NPC sells is shown.</summary>
    public bool Shop;
    /// <summary>Only there while nothing else is.</summary>
    public bool Spare;
}

/// <summary>Reads the talks of a map: every "talk" in it is one line, and its answers name the lines they lead to.</summary>
internal static class TalkPlan
{
    // As the game's own talks have them.
    public const string GoOn = "(Continue)", Leave = "(Leave)";
    public const int MostAnswers = 9;
    /// <summary>What an answer leads to if she wants to buy something, as long as nothing in the map has that name.</summary>
    public const string Shop = "shop";

    /// <param name="get">A key of a talk, "" if it has none.</param>
    /// <param name="other">Is there a door, an NPC or an item of this name?</param>
    /// <param name="problem">Hears about everything that doesn't fit.</param>
    /// <param name="settable">Is there anything that sets off this name?</param>
    public static List<TalkLine> Read<T>(IEnumerable<T> talks, Func<T, string, string> get, Func<string, bool> other, Action<string> problem,
        Func<string, bool> settable = null)
    {
        var lines = new List<(TalkLine Line, T From)>();
        var named = new Dictionary<string, List<TalkLine>>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in talks)
        {
            string name = get(t, "targetname").Trim(), text = Plain(get(t, "text"));
            if (name.Length == 0) { problem($"the talk \"{Short(text)}\" has no targetname, so nothing leads to it"); continue; }
            if (!named.TryGetValue(name, out var ways)) named[name] = ways = new();
            var line = new TalkLine { Name = name, Text = text, Needs = JournalPlan.Names(get(t, "needs")), Unless = JournalPlan.Names(get(t, "unless")), Takes = get(t, "takes").Trim(), Ways = ways };
            if (ways.Exists(w => Alike(w.Needs, line.Needs) && Alike(w.Unless, line.Unless) && Same(w.Takes, line.Takes)))
            {
                problem($"there are two talks called '{name}' with the same needs and unless, only the first one counts");
                continue;
            }
            ways.Add(line);
            if (text.Length == 0) { problem($"the talk '{name}' has no text"); line.Text = "..."; }
            lines.Add((line, t));
        }

        // Where a name leads to: a line, and whatever else is called that.
        (TalkLine, string, bool) Lead(string from, string to)
        {
            if (to.Length == 0) return (null, "", false);
            var next = named.TryGetValue(to, out var ways) ? ways[0] : null;
            bool more = other(to);
            bool shop = next is null && !more && Same(to, Shop);
            if (next is null && !more && !shop) problem($"the talk '{from}' leads to '{to}', which isn't there");
            return (next, more ? to : "", shop);
        }

        bool Can(string name) => named.ContainsKey(name) || settable?.Invoke(name) == true;

        foreach (var (line, t) in lines)
        {
            foreach (string n in line.Needs.Concat(line.Unless))
                if (!Can(n)) problem($"the talk '{line.Name}' asks for '{n}', which is no talk and never set off");
            for (int n = 1; n <= MostAnswers; n++)
            {
                string text = Plain(get(t, "answer" + n)), to = get(t, "target" + n).Trim(), needs = get(t, "needs" + n).Trim();
                if (text.Length == 0 && to.Length == 0)
                {
                    if (needs.Length > 0) problem($"the talk '{line.Name}' has a needs{n}, but no answer{n}");
                    continue;
                }
                var (next, off, shop) = Lead(line.Name, to);
                if (needs.Length > 0 && !Can(needs))
                {
                    problem($"answer {n} of the talk '{line.Name}' needs '{needs}', which is no talk and never set off, so it's always shown");
                    needs = "";
                }
                line.Answers.Add(new TalkAnswer { Text = text.Length > 0 ? text : GoOn, Next = next, SetsOff = off, Needs = needs, Shop = shop });
            }
            var (after, sets, buy) = Lead(line.Name, get(t, "target").Trim());
            line.SetsOff = sets;
            if (line.Answers.Count == 0) line.Answers.Add(new TalkAnswer { Text = after is null && !buy ? Leave : GoOn, Next = after, Shop = buy });
            else if (after is not null || buy) problem($"the talk '{line.Name}' has answers, so these say how it goes on, not its target '{after?.Name ?? Shop}'");
            // She must always be able to say something, or the talk would never end.
            if (line.Answers.TrueForAll(a => a.Choosy)) line.Answers.Add(new TalkAnswer { Text = Leave, Spare = true });
        }
        return lines.ConvertAll(l => l.Line);
    }

    /// <summary>
    /// Which of the lines of one name is said now. If several fit it's the one that asks for the most, and of those the
    /// first. Null if none fits.
    /// </summary>
    /// <param name="has">Was this talk heard, or this name set off, by now?</param>
    /// <param name="by">The answer that leads to it (null: none): what it sets off counts already, but not the talk it leads to.</param>
    /// <param name="got">Has she an item of this kind on her?</param>
    public static TalkLine Now(TalkLine line, Predicate<string> has, TalkAnswer by = null, Predicate<string> got = null)
    {
        bool Has(string name) => has(name) || by is not null && Same(name, by.SetsOff) && !Same(name, line.Name);
        return line.Ways.Where(w => Array.TrueForAll(w.Needs, Has) && !Array.Exists(w.Unless, Has) && (w.Takes.Length == 0 || got?.Invoke(w.Takes) == true))
            .OrderByDescending(w => w.Needs.Length + w.Unless.Length + (w.Takes.Length > 0 ? 1 : 0)).FirstOrDefault();
    }

    /// <summary>What is said if nothing of that name fits.</summary>
    public static TalkLine Else(TalkLine line) => line.Ways.Find(w => w.Takes.Length == 0) ?? line.Ways[0];

    /// <summary>What she can answer to a line, by what she has heard and what was set off so far, this line included. Never nothing.</summary>
    /// <param name="got">Has she an item of this kind on her, after this line?</param>
    public static List<TalkAnswer> Shown(TalkLine line, Predicate<string> has, Predicate<string> got = null)
    {
        var shown = line.Answers.FindAll(a => !a.Spare && (a.Needs.Length == 0 || Same(a.Needs, line.Name) || has(a.Needs)) && (!a.Hands || Now(a.Next, has, a, got) is not null));
        return shown.Count > 0 ? shown : line.Answers.FindAll(a => a.Spare);
    }

    private static bool Alike(string[] a, string[] b) => new HashSet<string>(a, StringComparer.OrdinalIgnoreCase).SetEquals(b);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Text as it's written in the editor, where \n stands for a new line.</summary>
    private static string Plain(string s) => s.Trim().Replace("\\n", "\n");

    private static string Short(string s) => s.Length <= 40 ? s : s[..40] + "...";
}
