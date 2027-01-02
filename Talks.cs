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
    private static readonly Dictionary<IntPtr, Thing> Who = new(); // the same ones, as the map has them
    private static Thing _with; // the one she talks to
    private static bool _talking;

    /// <summary>The NPC she talks to, or has talked to last (null: none yet), and whether they are at it right now.</summary>
    public static Thing With => _with;
    public static bool On { get; private set; }

    // What she can answer to each line right now, and all she could ever answer to it. The game knows them by their
    // number in the list it's given, so the list only has those that are shown.
    private static readonly List<List<TalkAnswer>> Shown = new();
    private static readonly List<(DialogueNode Says, DialogueNode Node, List<Comment> All)> Hers = new();
    // Which line an answer leads to right now, where several have that name.
    private static readonly Dictionary<TalkAnswer, TalkLine> Leads = new();
    private static readonly HashSet<string> Heard = new(StringComparer.OrdinalIgnoreCase);
    private static TalkLine _next; // the line that is about to be said
    private static readonly Dictionary<string, (string Prefab, string Name)?> Kinds = new(StringComparer.OrdinalIgnoreCase); // the items she can hand over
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
        Who.Clear();
        _with = null;
        On = false;
        Peaceful.Clear();
        Told.Clear();
        Shown.Clear();
        Hers.Clear();
        Leads.Clear();
        Kinds.Clear();
        Heard.Clear();
        _next = null;
        _number = -1;
        _some = false;
        if (old is not null) Util.Try("Taking the map's talks out of the game", () => { if (Find(old) is >= 0 and var i) VD.diags.RemoveAt(i); });
    }

    public static void Read(Level level)
    {
        _map = level.Entry.Name;
        Trade(level);
        // What waits for a talk's own name hears of it when she hears the talk, not when an answer leads there.
        bool Talk(string name) => level.Things.Exists(t => t.Is("talk") && Same(t.Text("targetname"), name));
        bool Other(string name) => level.Parts.Exists(p => (p.IsDoor || p.IsLift) && Same(p.Thing.Text("targetname"), name))
                                   || level.Things.Exists(t => (t.Comes || Music.Is(t) || Actions.Is(t) || t.Is("light")) && Same(t.Text("targetname"), name))
                                   || !Talk(name) && (Journal.Waits(name) || level.Things.Exists(t => JournalPlan.Is(t.Class.ToLowerInvariant()) && Same(t.Text("targetname"), name)));
        _lines = TalkPlan.Read(level.Things.Where(t => t.Is("talk")), (t, key) => t.Text(key), Other, p => Plugin.L.LogWarning($"{_map}: {p}."), Journal.CanHappen);
        foreach (var l in _lines)
            if (l.Takes.Length > 0 && !Kinds.ContainsKey(l.Takes) && (Kinds[l.Takes] = Things.ItemNamed(l.Takes)) is null)
                Plugin.L.LogWarning($"{_map}: the talk '{l.Name}' takes the item '{l.Takes}', which isn't there, so she never has one.");
        int talkers = level.Things.Count(t => t.Is("npc") && Wants(t));
        _some = talkers > 0;
        if (Saves.Kept is { } save) Heard.UnionWith(_lines.Select(l => l.Name).Where(save.Heard.Contains));
        int choosy = _lines.Count(Choosy), several = _lines.Count(l => l.Ways.Count > 1 && l.Ways[0] == l);
        if (_lines.Count > 0 || talkers > 0)
            Plugin.L.LogInfo($"Talks: {_lines.Count} lines, {talkers} NPCs that talk{(choosy > 0 ? $", {choosy} lines with answers that need something" : "")}{(several > 0 ? $", {several} said in different ways" : "")}{(Heard.Count > 0 ? $", {Heard.Count} heard before" : "")}.");
        if (_lines.Count > 0) _diags = Build(_lines);
    }

    /// <summary>Who sells something, but has no talk in the map, gets a short one: buying begins with talking, as in the game.</summary>
    private static void Trade(Level level)
    {
        const string name = "(trade)";
        var those = level.Things.Where(t => Boxes.Sells(t) && !Wants(t)).ToList();
        if (those.Count == 0) return;
        foreach (var t in those) t.Keys["talk"] = name;
        level.Things.Add(new Thing
        {
            Class = "talk",
            Keys = new(StringComparer.OrdinalIgnoreCase) { ["targetname"] = name, ["text"] = "What do you need?", ["answer1"] = "Show me what you have.", ["target1"] = TalkPlan.Shop, ["answer2"] = TalkPlan.Leave }
        });
    }

    public static void Keep(Kept save) => save.Heard.UnionWith(Heard);

    private static bool Choosy(TalkLine line) => line.Answers.Exists(a => a.Choosy);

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
            Hers.Add((says[i], answers, Enumerable.Range(0, lines[i].Answers.Count).Select(n => answers.comment[n]).ToList()));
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
        lines.overrideStartNode = at * 2; // or another one of that name, see Before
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
        Who[talk.Pointer] = t;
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
        if (_talking) return;
        _next = Pick(first, null);
        who.assign.overrideStartNode = _lines.IndexOf(_next) * 2;
        Choose(_next);
    }

    private static bool Has(string name) => Heard.Contains(name) || Journal.Happened(name);

    /// <summary>What is said under this name now, by what has happened.</summary>
    private static TalkLine Pick(TalkLine line, TalkAnswer by)
    {
        if (TalkPlan.Now(line, Has, by, n => Got(n, null)) is { } now) return now;
        Plugin.L.LogWarning($"{_map}: no talk called '{line.Name}' fits what has happened, so the first one is said. One of them should have neither needs nor unless.");
        return TalkPlan.Else(line);
    }

    /// <summary>Has she such an item to give away, once this line is said, which may take one itself?</summary>
    private static bool Got(string item, TalkLine now)
    {
        if (Kinds.GetValueOrDefault(item) is not { } kind) return false;
        return Supplies.OnHer(kind, true).Count > (now is not null && Kinds.GetValueOrDefault(now.Takes) == kind ? 1 : 0);
    }

    private static void Ready()
    {
        // The game reads the list of its own dialogues when it needs the first one, and only while the list is empty.
        if (VD.diags is null || VD.diags.Count == 0) VD.FetchDiags();
        if (Find(_diags) < 0) VD.diags.Add(_diags);
        _diags.loaded = true; // nothing the game would have to read from a file
    }

    /// <summary>Works out what she can answer to each line, and where that leads. True if it has changed anywhere.</summary>
    /// <param name="now">The line she is about to hear: what comes with it counts already (null: none).</param>
    private static bool Choose(TalkLine now)
    {
        bool Happened(string name) => Has(name) || now is not null && (Same(name, now.Name) || Same(name, now.SetsOff));
        bool changed = false;
        bool Item(string item) => Got(item, now);
        for (int i = 0; i < _lines.Count; i++)
        {
            foreach (var a in _lines[i].Answers)
                if (a.Next is { Ways.Count: > 1 }) changed |= Lead(i, a, TalkPlan.Now(a.Next, Happened, null, Item) ?? TalkPlan.Else(a.Next));
            if (!Choosy(_lines[i])) continue;
            var shown = TalkPlan.Shown(_lines[i], Happened, Item);
            if (shown.SequenceEqual(Shown[i])) continue;
            Shown[i] = shown;
            Offer(i, shown);
            changed = true;
        }
        return changed;
    }

    /// <summary>Lets this answer of a line lead to another one. False if it does already.</summary>
    private static bool Lead(int line, TalkAnswer a, TalkLine to)
    {
        if (Leads.GetValueOrDefault(a, a.Next) == to) return false;
        Leads[a] = to;
        Hers[line].All[_lines[line].Answers.IndexOf(a)].outNode = Hers[_lines.IndexOf(to)].Says;
        return true;
    }

    /// <summary>
    /// The game has worked out which answers end each talk: Esc gives the first of them for her. Buying something isn't
    /// leaving, so those that open a shop are none of them.
    /// </summary>
    private static void WaysOut(UIConversationPanel panel)
    {
        if (!Util.Alive(panel) || panel.exitOptions is not { } ways) return;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (!Shown[i].Exists(a => a.Shop) || !ways.ContainsKey(i * 2 + 1)) continue;
            var those = ways[i * 2 + 1];
            for (int n = 0; n < Shown[i].Count; n++)
                if (Shown[i][n].Shop) those.Remove(n);
        }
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
        if (Ours)
        {
            _with = Who.GetValueOrDefault(who.Pointer);
            On = true;
            Util.Try("The ways out of a talk", () => WaysOut(GameObjects.Instance.convoPanel));
            Said(_next ?? first);
        }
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
        _next = a.Next is null ? null : Pick(a.Next, a);
        if (_next is not null) Lead(line, a, _next);
        return a;
    }

    /// <summary>
    /// The game has gone on to the next line, but shows nothing of it yet. Only now other answers may be shown than
    /// before: the game knows hers by its number.
    /// </summary>
    public static void Answered(UIConversationPanel panel, TalkAnswer a)
    {
        _number = -1;
        Plugin.L.LogInfo($"Talk: she answers \"{a.Text}\"{(a.Next is null ? ", the end" : "")}.");
        if (a.Next is null) Over(); // before what the answer sets off: a song of its own goes on
        Parts.SetOff(a.SetsOff);
        if (a.Shop) Boxes.Buy(_with, panel);
        if (a.Next is null) return;
        Said(_next ?? a.Next);
        // Which answers Esc may give for her goes by their numbers, too.
        if (!Choose(null)) return;
        panel.cacheExitPaths();
        WaysOut(panel);
    }

    /// <summary>A talk can end without an answer, too: when the NPC is attacked, or she dies.</summary>
    public static void Tick()
    {
        if (On && !Ours) Over();
    }

    private static void Over()
    {
        if (!On) return;
        On = false;
        Music.TalkOver();
    }

    private static void Said(TalkLine line)
    {
        Heard.Add(line.Name);
        if (Kinds.GetValueOrDefault(line.Takes) is { } kind) Util.Try("Handing over an item", () => Journal.Give(kind));
        Journal.Heard(line.Name);
        int all = line.Answers.Count(a => !a.Spare), shown = Shown[_lines.IndexOf(line)].Count(a => !a.Spare);
        Plugin.L.LogInfo($"Talk: '{line.Name}'{(line.Ways.Count > 1 ? $", way {line.Ways.IndexOf(line) + 1} of {line.Ways.Count}" : "")}{(shown < all ? $", with {shown} of its {all} answers" : "")}.");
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
