using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VIDE_Data;

namespace MapImporter;

/// <summary>
/// NPCs she can talk to. The talks run in the game's own window: the map's lines are handed to the game as one of its
/// own dialogues, in which every NPC has a line it begins with. What a line sets off in the map is up to the mod.
/// </summary>
internal static class Talks
{
    private const string Dialogue = "Map Importer";

    private static List<TalkLine> _lines = new();
    private static Diags _diags;
    private static string _map;
    private static readonly Dictionary<IntPtr, TalkLine> Talkers = new(); // by their NPCConversation
    private static bool _talking;

    // What she can answer to each line right now, and all she could ever answer to it. The game knows them by their
    // number in the list it's given, so the list only has those that are shown.
    private static readonly List<List<TalkAnswer>> Shown = new();
    private static readonly List<(DialogueNode Node, List<Comment> All)> Hers = new();
    private static readonly HashSet<TalkLine> Heard = new();
    private static int _number = -1; // the answer she's giving, counted among all of its line

    // The same NPCs by their EnemyController, and whether the map has any at all.
    private static readonly HashSet<IntPtr> Peaceful = new();
    private static readonly HashSet<string> Told = new();
    private static bool _some;

    public static bool Any => Talkers.Count > 0;

    /// <summary>Does the map have this NPC talk? Then it isn't hostile from the start: the hostile ones don't talk.</summary>
    public static bool Wants(Thing npc) => npc.Text("talk").Length > 0;

    public static void Clear()
    {
        var old = _diags;
        _diags = null;
        _lines = new();
        _map = null;
        Talkers.Clear();
        Peaceful.Clear();
        Told.Clear();
        Shown.Clear();
        Hers.Clear();
        Heard.Clear();
        _number = -1;
        _some = false;
        if (old is not null) Util.Try("Taking the map's talks out of the game", () => { if (Find(old) is >= 0 and var i) VD.diags.RemoveAt(i); });
    }

    public static void Read(Level level)
    {
        _map = level.Entry.Name;
        bool Other(string name) => level.Parts.Exists(p => p.IsDoor && Same(p.Thing.Text("targetname"), name))
                                   || level.Things.Exists(t => (t.Is("npc") || t.Is("item")) && Same(t.Text("targetname"), name));
        _lines = TalkPlan.Read(level.Things.Where(t => t.Is("talk")), (t, key) => t.Text(key), Other, p => Plugin.L.LogWarning($"{_map}: {p}."));
        int talkers = level.Things.Count(t => t.Is("npc") && Wants(t));
        _some = talkers > 0;
        if (Saves.Kept is { } save) Heard.UnionWith(_lines.Where(l => save.Heard.Contains(l.Name)));
        int choosy = _lines.Count(Choosy);
        if (_lines.Count > 0 || talkers > 0)
            Plugin.L.LogInfo($"Talks: {_lines.Count} lines, {talkers} NPCs that talk{(choosy > 0 ? $", {choosy} lines with answers that need something, {Heard.Count} heard before" : "")}.");
        if (_lines.Count > 0) _diags = Build(_lines);
    }

    public static void Keep(Kept save) => save.Heard.UnionWith(Heard.Select(l => l.Name));

    private static bool Choosy(TalkLine line) => line.Answers.Exists(a => a.Needs is not null);

    /// <summary>The lines as the game has its dialogues: what an NPC says is one node, what she can answer the next.</summary>
    private static Diags Build(List<TalkLine> lines)
    {
        static DialogueNode Node(int id, bool hers) => new() { ID = id, isPlayer = hers, playerTag = "" };
        static void Add(DialogueNode to, string text, DialogueNode next) => to.comment.Add(new Comment { text = text, extraData = "", inputSet = to, outNode = next, visible = true });

        var says = lines.Select((_, i) => Node(i * 2, false)).ToList();
        var d = new Diags { name = Dialogue, loadTag = "", start = 0 };
        for (int i = 0; i < lines.Count; i++)
        {
            var answers = Node(i * 2 + 1, true);
            Add(says[i], lines[i].Text, answers);
            foreach (var a in lines[i].Answers) Add(answers, a.Text, a.Next is null ? null : says[lines.IndexOf(a.Next)]);
            Shown.Add(lines[i].Answers);
            Hers.Add((answers, Enumerable.Range(0, lines[i].Answers.Count).Select(n => answers.comment[n]).ToList()));
            d.playerNodes.Add(says[i]);
            d.playerNodes.Add(answers);
        }
        d.loaded = true;
        return d;
    }

    /// <summary>Makes this NPC one she can talk to, if the map says so. Before it starts, or when a save has brought it back.</summary>
    public static void Give(Thing t, EnemyController ec)
    {
        if (!Wants(t) || !Util.Alive(ec)) return;
        string first = t.Text("talk");
        int at = _lines.FindIndex(l => Same(l.Name, first));
        if (at < 0)
        {
            Plugin.L.LogWarning($"{_map}: the NPC '{t.Text("name")}' at {t.Where} should begin with the talk '{first}', which isn't there.");
            return;
        }
        var go = ec.gameObject;
        var use = go.GetComponent<Interaction>();
        var f = go.GetComponent<frob>();
        if (!Util.Alive(use) || !Util.Alive(f))
        {
            Plugin.L.LogWarning($"{_map}: '{t.Text("name")}' at {t.Where} is a kind of NPC the use key does nothing on, so she can't talk to it.");
            return;
        }
        var lines = go.GetComponent<VIDE_Assign>();
        if (!Util.Alive(lines)) lines = go.AddComponent<VIDE_Assign>();
        var names = new Il2CppSystem.Collections.Generic.List<string>();
        names.Add(Dialogue);
        lines.diags = names;
        lines.assignedIndex = 0;
        lines.assignedDialogue = Dialogue;
        lines.overrideStartNode = at * 2;
        lines.preload = false;

        string name = Name(t, ec, f);
        f.Fullname = f.ShortName = name; // "Press X to talk to ..."
        var talk = go.GetComponent<NPCConversation>();
        if (!Util.Alive(talk)) talk = go.AddComponent<NPCConversation>();
        talk.assign = lines;
        talk.EC = ec;
        talk.NPCName = name;
        talk.enabled = true;
        ec.friendly = true;
        use.convo = talk;
        Talkers[talk.Pointer] = _lines[at];
        Peaceful.Add(ec.Pointer);
    }

    /// <summary>What it's called while it talks. Most soldiers are just an "Enemy" to the game.</summary>
    private static string Name(Thing t, EnemyController ec, frob f)
    {
        string title = t.Text("title");
        if (title.Length > 0) return title;
        foreach (var name in new[] { f.Fullname, ec.CharacterName })
            if (!string.IsNullOrWhiteSpace(name) && !Same(name.Trim(), "Enemy")) return name.Trim();
        return "Someone";
    }

    // ------------------------------------------------------------------ peace

    /// <summary>
    /// An NPC is about to take somebody for its enemy: by sight, because its squad says so, or because it was hit. Those
    /// who talk stay out of that, on both sides: a soldier of the Bandits would shoot a civilian on sight, and nobody can
    /// be talked to in a fight. It's over once she has attacked them.
    /// </summary>
    public static bool MayFight(Senses who, Transform whom)
    {
        if (!_some) return true;
        if (Saves.Resume is not null) return false; // the NPCs of a save are back, but nobody knows yet which of them talk
        var one = who.GetComponentInParent<EnemyController>();
        var other = Util.Alive(whom) ? whom.GetComponentInParent<EnemyController>() : null;
        if (!Calm(one) && !Calm(other)) return true;
        if (Told.Count < 10 && Util.Alive(one))
        {
            string pair = $"'{one.CharacterName}' ({one.Faction}) leaves {(Util.Alive(other) ? $"'{other.CharacterName}' ({other.Faction})" : "her")} alone";
            if (Told.Add(pair)) Plugin.L.LogInfo($"Peace: {pair}, as {(Calm(one) ? "it" : "that one")} talks.");
        }
        return false;
    }

    private static bool Calm(EnemyController ec) =>
        Util.Alive(ec) && Peaceful.Contains(ec.Pointer) && ec.friendly && !ec.squadHatesPlayer && ec.status != EnemyController.AIStatus.possessed;

    // ------------------------------------------------------------------ while they talk

    private static bool Ours => _diags is not null && VD.assigned is { } a && a.assignedDialogue == Dialogue;

    /// <summary>Somebody is about to talk. If it's one of the map's, the game has to know the map's lines.</summary>
    public static void Before(NPCConversation who)
    {
        _talking = Ours;
        if (_diags is null || !Talkers.TryGetValue(who.Pointer, out var first)) return;
        Ready();
        if (!_talking) Choose(first);
    }

    private static void Ready()
    {
        // The game reads the list of its own dialogues when it needs the first one, and only while the list is empty.
        if (VD.diags is null || VD.diags.Count == 0) VD.FetchDiags();
        if (Find(_diags) < 0) VD.diags.Add(_diags);
        _diags.loaded = true; // nothing the game would have to read from a file
    }

    /// <summary>Works out what she can answer now that she hears this line. True if that has changed anywhere.</summary>
    private static bool Choose(TalkLine now)
    {
        bool changed = false;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (!Choosy(_lines[i])) continue;
            var shown = TalkPlan.Shown(_lines[i], l => l == now || Heard.Contains(l));
            if (shown.SequenceEqual(Shown[i])) continue;
            Shown[i] = shown;
            Offer(i, shown);
            changed = true;
        }
        return changed;
    }

    private static void Offer(int line, List<TalkAnswer> answers)
    {
        var list = new Il2CppSystem.Collections.Generic.List<Comment>();
        foreach (var a in answers) list.Add(Hers[line].All[_lines[line].Answers.IndexOf(a)]);
        Hers[line].Node.comment = list;
    }

    /// <summary>
    /// The diary looks up what was said by its number whenever a talk is opened in it. By then more or fewer answers may
    /// be shown than when she gave hers, so it counts among all of them (see Logged), and gets to see all of them.
    /// </summary>
    public static void Diary(bool open)
    {
        if (_diags is null) return;
        if (open) Ready();
        for (int i = 0; i < _lines.Count; i++)
            if (Choosy(_lines[i])) Offer(i, open ? _lines[i].Answers : Shown[i]);
    }

    /// <summary>The number the diary should remember her answer by, given the one the game has for it.</summary>
    public static int Logged(int number)
    {
        if (_number >= 0) number = _number;
        _number = -1;
        return number;
    }

    public static void Begun(NPCConversation who)
    {
        if (_talking || !Talkers.TryGetValue(who.Pointer, out var first)) return;
        if (Ours) Said(first);
        else Plugin.L.LogInfo($"Talk: '{who.NPCName}' doesn't want to talk right now.");
    }

    /// <summary>The answer she's about to give (null: it's none, or not in one of the map's talks).</summary>
    public static TalkAnswer Chosen(UIConversationPanel panel, int number)
    {
        _number = -1;
        if (number < 0 || !Ours || panel.data is not { isPlayer: true } now) return null;
        int line = now.nodeID / 2;
        if (line >= _lines.Count || number >= Shown[line].Count) return null;
        var a = Shown[line][number];
        _number = _lines[line].Answers.IndexOf(a);
        // The game knows by their numbers, too, which answers Esc may give for her.
        if (a.Next is not null && Choose(a.Next)) panel.cacheExitPaths();
        return a;
    }

    public static void Answered(TalkAnswer a)
    {
        _number = -1;
        Plugin.L.LogInfo($"Talk: she answers \"{a.Text}\"{(a.Next is null ? ", the end" : "")}.");
        Parts.SetOff(a.SetsOff);
        if (a.Next is not null) Said(a.Next);
    }

    private static void Said(TalkLine line)
    {
        Heard.Add(line);
        int all = line.Answers.Count(a => !a.Spare), shown = Shown[_lines.IndexOf(line)].Count(a => !a.Spare);
        Plugin.L.LogInfo($"Talk: '{line.Name}'{(shown < all ? $", with {shown} of its {all} answers" : "")}.");
        Parts.SetOff(line.SetsOff);
    }

    private static int Find(Diags d)
    {
        var all = VD.diags;
        for (int i = 0; i < (all?.Count ?? 0); i++)
            if (all[i]?.Pointer == d.Pointer) return i;
        return -1;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
