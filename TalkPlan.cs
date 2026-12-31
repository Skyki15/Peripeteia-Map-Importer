using System;
using System.Collections.Generic;

namespace MapImporter;

/// <summary>Something an NPC says, and what she can answer to it.</summary>
internal sealed class TalkLine
{
    public string Name, Text;
    /// <summary>Name of the doors, NPCs and items it sets off when it's said ("": none).</summary>
    public string SetsOff = "";
    /// <summary>Never empty: a talk of the game's always waits for her before it ends.</summary>
    public readonly List<TalkAnswer> Answers = new();
}

internal sealed class TalkAnswer
{
    public string Text;
    /// <summary>The line that follows (null: the talk is over).</summary>
    public TalkLine Next;
    public string SetsOff = "";
    /// <summary>The line she must have heard before this answer shows up (null: it's always there).</summary>
    public TalkLine Needs;
    /// <summary>Only there while nothing else is.</summary>
    public bool Spare;
}

/// <summary>Reads the talks of a map: every "talk" in it is one line, and its answers name the lines they lead to.</summary>
internal static class TalkPlan
{
    // As the game's own talks have them.
    public const string GoOn = "(Continue)", Leave = "(Leave)";
    private const int MostAnswers = 9;

    /// <param name="get">A key of a talk, "" if it has none.</param>
    /// <param name="other">Is there a door, an NPC or an item of this name?</param>
    /// <param name="problem">Hears about everything that doesn't fit.</param>
    public static List<TalkLine> Read<T>(IEnumerable<T> talks, Func<T, string, string> get, Func<string, bool> other, Action<string> problem)
    {
        var lines = new List<(TalkLine Line, T From)>();
        var named = new Dictionary<string, TalkLine>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in talks)
        {
            string name = get(t, "targetname").Trim(), text = Plain(get(t, "text"));
            if (name.Length == 0) { problem($"the talk \"{Short(text)}\" has no targetname, so nothing leads to it"); continue; }
            var line = new TalkLine { Name = name, Text = text };
            if (!named.TryAdd(name, line)) { problem($"there are two talks called '{name}', only the first one counts"); continue; }
            if (text.Length == 0) { problem($"the talk '{name}' has no text"); line.Text = "..."; }
            lines.Add((line, t));
        }

        // Where a name leads to: a line, and whatever else is called that.
        (TalkLine, string) Lead(string from, string to)
        {
            if (to.Length == 0) return (null, "");
            named.TryGetValue(to, out var next);
            bool more = other(to);
            if (next is null && !more) problem($"the talk '{from}' leads to '{to}', which isn't there");
            return (next, more ? to : "");
        }

        foreach (var (line, t) in lines)
        {
            for (int n = 1; n <= MostAnswers; n++)
            {
                string text = Plain(get(t, "answer" + n)), to = get(t, "target" + n).Trim(), needs = get(t, "needs" + n).Trim();
                if (text.Length == 0 && to.Length == 0)
                {
                    if (needs.Length > 0) problem($"the talk '{line.Name}' has a needs{n}, but no answer{n}");
                    continue;
                }
                var (next, off) = Lead(line.Name, to);
                TalkLine heard = null;
                if (needs.Length > 0 && !named.TryGetValue(needs, out heard))
                    problem($"answer {n} of the talk '{line.Name}' needs the talk '{needs}', which isn't there, so it's always shown");
                line.Answers.Add(new TalkAnswer { Text = text.Length > 0 ? text : GoOn, Next = next, SetsOff = off, Needs = heard });
            }
            // She must always be able to say something, or the talk would never end.
            if (line.Answers.Count > 0 && line.Answers.TrueForAll(a => a.Needs is not null)) line.Answers.Add(new TalkAnswer { Text = Leave, Spare = true });
            var (after, sets) = Lead(line.Name, get(t, "target").Trim());
            line.SetsOff = sets;
            if (line.Answers.Count == 0) line.Answers.Add(new TalkAnswer { Text = after is null ? Leave : GoOn, Next = after });
            else if (after is not null) problem($"the talk '{line.Name}' has answers, so these say how it goes on, not its target '{after.Name}'");
        }
        return lines.ConvertAll(l => l.Line);
    }

    /// <summary>What she can answer to a line, by what she has heard so far, this line included. Never nothing.</summary>
    public static List<TalkAnswer> Shown(TalkLine line, Predicate<TalkLine> heard)
    {
        var shown = line.Answers.FindAll(a => !a.Spare && (a.Needs is null || a.Needs == line || heard(a.Needs)));
        return shown.Count > 0 ? shown : line.Answers.FindAll(a => a.Spare);
    }

    /// <summary>Text as it's written in the editor, where \n stands for a new line.</summary>
    private static string Plain(string s) => s.Trim().Replace("\\n", "\n");

    private static string Short(string s) => s.Length <= 40 ? s : s[..40] + "...";
}
