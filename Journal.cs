using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// What she writes in the map being played, in the game's own journal. The journal's part in the game's save stays empty:
/// what belongs in it follows from what has been set off (see <see cref="JournalPlan"/>), and it's written anew after
/// loading.
/// </summary>
internal static class Journal
{
    private const float FadeIn = 4f; // seconds until the level is to be seen

    /// <summary>NPCs and items that set something off together: when the last one is dead or taken, or used up.</summary>
    private sealed class Bunch
    {
        public string Name;
        public List<Thing> All;
        public bool Used, Over;
        /// <summary>What it's called in a save.</summary>
        public string Key => Used ? "used|" + Name : Name;
    }

    private static JournalPlan _plan = new();
    private static List<Bunch> _bunches = new();
    private static readonly HashSet<Thing> Taken = new(), Spent = new(), Given = new();
    // Which item those are that set something off when they're used up, and which of each kind she had a moment ago.
    private static readonly Dictionary<Thing, (string Prefab, string Name)> Kinds = new();
    private static readonly Dictionary<(string, string), List<ItemInfo>> Had = new();
    private static Dictionary<Thing, string> _names = new();
    private static readonly HashSet<string> Settable = new(StringComparer.OrdinalIgnoreCase), Asked = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Calls = new(StringComparer.OrdinalIgnoreCase); // those that are more than a talk she hears
    private static readonly List<(JournalEntry What, QuestLogEntry Shown)> Written = new();
    private static string _map;
    private static float _age, _look;
    private static bool _begun, _some;
    private static int _number;

    public static void Clear()
    {
        _plan = new();
        _bunches = new();
        _names = new();
        Taken.Clear();
        Spent.Clear();
        Given.Clear();
        Kinds.Clear();
        Had.Clear();
        Settable.Clear();
        Calls.Clear();
        Asked.Clear();
        Written.Clear();
        _map = null;
        _age = _look = 0f;
        _begun = _some = false;
        Ending.Clear();
    }

    /// <summary>Before the talks and parts: they want to know which names there are.</summary>
    public static void Build(Level level)
    {
        _map = level.Entry.Name;
        foreach (var t in level.Things.Concat(level.Parts.Select(p => p.Thing)))
        {
            if (t.Is("trigger_teleport") || t.Is("patrol") || t.Is("path_corner")) continue;
            Settable.Add(t.Text(t.Is("npc") ? "death" : "target")); // an NPC's target is the way it walks
            if (t.Is("item")) Settable.Add(t.Text("used"));
            if (Hacks.Wanted(t)) Settable.Add(t.Text("alarm"));
            if (!t.Is("talk")) continue;
            Asked.UnionWith(JournalPlan.Names(t.Text("needs")).Concat(JournalPlan.Names(t.Text("unless"))));
            for (int n = 1; n <= TalkPlan.MostAnswers; n++)
            {
                Settable.Add(t.Text("target" + n));
                Asked.Add(t.Text("needs" + n));
            }
        }
        Calls.UnionWith(Settable);
        Settable.UnionWith(level.Things.Where(t => t.Is("talk")).Select(t => t.Text("targetname"))); // when she hears it
        Settable.Remove("");
        List<Bunch> By(Func<Thing, string> name, bool used) =>
            level.Things.Where(t => name(t).Length > 0).GroupBy(name, StringComparer.OrdinalIgnoreCase).Select(g => new Bunch { Name = g.Key, All = g.ToList(), Used = used }).ToList();
        // First what she takes, then what she has used: both can happen between two looks.
        _bunches = By(Ends, false);
        _bunches.AddRange(By(t => t.Is("item") ? t.Text("used") : "", true));
        foreach (var t in _bunches.Where(b => b.Used).SelectMany(b => b.All))
            if (Things.ItemNamed(t.Text("name", "Medkit")) is { } kind) Kinds[t] = kind;
        _names = Things.Names(level);
        var kinds = level.Things.Where(t => JournalPlan.Is(t.Class.ToLowerInvariant())).ToList();
        _plan = JournalPlan.Read(kinds.Select(t => (t.Class.ToLowerInvariant(), (Func<string, string>)(key => t.Text(key)))), Settable.Contains, p => Plugin.L.LogWarning($"{_map}: {p}."));
        foreach (var e in _plan.Entries) Asked.UnionWith(e.Needs.Concat(e.Unless));
        Asked.Remove("");
        _some = kinds.Count + _bunches.Count > 0;
        if (_some)
            Plugin.L.LogInfo($"Journal entries: {_plan.Entries.Count}, endings: {_plan.Ends.Count}; {_bunches.Count} names set off by NPCs that die and items she takes or uses up.");
    }

    /// <summary>What an NPC's death or taking an item sets off.</summary>
    private static string Ends(Thing t) => t.Is("npc") ? t.Text("death") : t.Is("item") ? t.Text("target") : "";

    /// <summary>Can this name be set off at all, by anything in the map?</summary>
    public static bool CanHappen(string name) => Settable.Contains(name);

    /// <summary>Does a button, trigger, talk or the like call this name, so that what waits for it can come?</summary>
    public static bool IsCalled(string name) => Calls.Contains(name);

    /// <summary>Was this name set off already?</summary>
    public static bool Happened(string name) => _plan.Has(name);

    /// <summary>Does an entry, a talk or an answer ask for this name, though nothing is called that?</summary>
    public static bool Waits(string name) => Asked.Contains(name);

    // ------------------------------------------------------------------ saving

    public static void Keep(Kept save)
    {
        save.Happened.AddRange(_plan.Happened);
        foreach (var b in _bunches)
            if (b.Over) save.Over.Add(b.Key);
        save.Taken.UnionWith(Taken.Select(t => _names[t]));
        save.Spent.UnionWith(Spent.Select(t => _names[t]));
        save.Given.UnionWith(Given.Select(t => _names[t]));
    }

    /// <summary>The game has loaded a save and emptied the journal: everything as it was.</summary>
    public static void Restore()
    {
        if (Saves.Kept is not { } save) return;
        foreach (var b in _bunches) b.Over = save.Over.Contains(b.Key);
        foreach (var (t, name) in _names)
        {
            if (save.Taken.Contains(name)) Taken.Add(t);
            if (save.Spent.Contains(name)) Spent.Add(t);
            if (save.Given.Contains(name)) Given.Add(t);
        }
        var written = _plan.Back(save.Happened);
        _begun = true;
        foreach (var e in written) Write(e);
        if (_some) Plugin.L.LogInfo($"Journal from the save: {written.Count} entries.");
        if (_plan.Due is { } end) Ending.Coming(end);
    }

    // ------------------------------------------------------------------ while the map runs

    /// <summary>A button, trigger or talk has set off this name, or something that is over.</summary>
    public static void SetOff(string name) => Tell(_plan.Call(name));

    /// <summary>She has heard this talk. In the game it's mostly talks that make her write something.</summary>
    public static void Heard(string talk)
    {
        if (Asked.Contains(talk) || _plan.Entries.Exists(e => Same(e.By, talk)) || _plan.Ends.Exists(e => Same(e.Name, talk))) SetOff(talk);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static void Tick()
    {
        if (!_some) return;
        _age += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (!_begun && _age >= FadeIn)
        {
            _begun = true;
            Tell(_plan.Begin());
        }
        if (Time.unscaledTime >= _look)
        {
            _look = Time.unscaledTime + 0.5f;
            if (Kinds.Count > 0) LookAtUsed();
            foreach (var b in _bunches)
                if (!b.Over && b.All.TrueForAll(b.Used ? Spent.Contains : Gone))
                {
                    b.Over = true;
                    Plugin.L.LogInfo($"'{b.Name}': {(b.All.Count == 1 ? "it's" : $"all {b.All.Count} are")} {(b.Used ? "used up" : "dead or taken")}.");
                    Parts.SetOff(b.Name);
                }
            // The game empties its journal when it loads, and that may take a moment longer than the rest.
            for (int i = 0; i < Written.Count; i++)
                if (!Util.Alive(Written[i].Shown)) { var all = Written.ConvertAll(w => w.What); Written.Clear(); foreach (var e in all) Write(e); break; }
        }
        Ending.Tick();
    }

    /// <summary>An NPC that has come and is dead, or an item she has or had. One she drops again counts as well.</summary>
    private static bool Gone(Thing t)
    {
        if (Taken.Contains(t)) return true;
        int at = Things.Placed.FindIndex(p => p.Thing == t);
        if (at < 0) return false; // it hasn't come yet
        var go = Things.Placed[at].Go;
        if (t.Is("npc")) return Things.Dead(go);
        if (Util.Alive(go) && !Hers(go)) return false;
        Taken.Add(t);
        return true;
    }

    private static GameObject Made(Thing t) => Things.Placed.FindIndex(p => p.Thing == t) is >= 0 and var at && Util.Alive(Things.Placed[at].Go) ? Things.Placed[at].Go : null;

    private static bool Empty(GameObject item) => item.GetComponent<ItemInfo>() is { } i && Util.Alive(i) && Supplies.Empty(i);

    /// <summary>
    /// Which of the map's items are used up. One medkit is as good as another: as long as she has one that isn't used up,
    /// nothing is missing yet.
    /// </summary>
    private static void LookAtUsed()
    {
        foreach (var kind in Kinds.Values.Distinct().ToList())
        {
            var full = Supplies.OnHer(kind, true);
            bool used = Had.TryGetValue(kind, out var had) && had.Exists(i => Util.Alive(i) && Supplies.Empty(i));
            Had[kind] = full;
            if (full.Count > 0) continue;
            foreach (var t in Kinds.Where(k => k.Value == kind).Select(k => k.Key).ToList())
            {
                if (Spent.Contains(t) || Given.Contains(t) || !Gone(t)) continue;
                // After loading it may not be known which of hers came from the map.
                if (Made(t) is { } go ? Empty(go) : used) Spent.Add(t);
            }
        }
    }

    /// <summary>She gives one of these to somebody: the one from the map, if she has it.</summary>
    public static void Give((string Prefab, string Name) kind)
    {
        var full = Supplies.OnHer(kind, true);
        if (full.Count == 0) { Plugin.L.LogWarning($"{_map}: she has no '{kind.Name}' to give away."); return; }
        var item = full.Find(i => Things.Placed.Exists(p => Util.Alive(p.Go) && p.Go.Pointer == i.gameObject.Pointer)) ?? full[^1];
        // Whichever it is, this one won't be used by her any more, unless it's still lying somewhere.
        var mine = Kinds.Where(k => k.Value == kind && !Spent.Contains(k.Key) && !Given.Contains(k.Key) && Gone(k.Key)).Select(k => k.Key).ToList();
        var from = mine.Find(t => Made(t) is { } go && go.Pointer == item.gameObject.Pointer) ?? mine.Find(t => Made(t) is not { } go || Hers(go) || Empty(go));
        if (from is not null) Given.Add(from);
        Supplies.TakeAway(item);
        Plugin.L.LogInfo($"She gives away '{kind.Name}', {full.Count - 1} left.");
    }

    private static bool Hers(GameObject go)
    {
        var item = go.GetComponent<ItemInfo>();
        var inv = GameObjects.Instance.inventory3D;
        return Util.Alive(item) && Util.Alive(inv) && inv.itemsInInventory is { } all && all.Contains(item);
    }

    private static void Tell(List<JournalEntry> news)
    {
        QuestLogEntry last = null;
        foreach (var e in news)
        {
            Plugin.L.LogInfo($"Journal: {e.Short}");
            if (Write(e) is { } shown) last = shown;
        }
        if (last is not null) Util.Try("Showing that the journal has changed", () => PopUp(last));
        if (_plan.Due is { } end) Ending.Coming(end);
    }

    // ------------------------------------------------------------------ the journal

    private static QuestLog Log()
    {
        var all = GameObjects.Instance;
        var log = Util.Alive(all) ? all.questLog : null;
        return Util.Alive(log) && Util.Alive(log.LogEntry) ? log : null;
    }

    private static QuestLogEntry Write(JournalEntry e)
    {
        QuestLogEntry entry = null;
        Util.Try("Writing into the journal", () =>
        {
            if (Log() is not { } log) { Plugin.L.LogWarning($"{_map}: the game's journal isn't there."); return; }
            var item = new QuestLog.questLogItem
            {
                // Entries are told apart by what is in them, and an empty list of pictures is not the same as none.
                name = $"{_map} {++_number}", questDescription = e.Text, attachedImages = new Il2CppReferenceArray<Texture2D>(0), AppearOnStart = false
            };
            // Without an object of the level it belongs to, the game leaves it out of its own save.
            log.addObjective(item, null, 0, true);
            var list = log.LogEntry.transform.parent;
            var made = list.GetChild(list.childCount - 1).GetComponent<QuestLogEntry>();
            if (!Util.Alive(made) || made.Pointer == log.LogEntry.Pointer) { Plugin.L.LogWarning($"{_map}: the journal didn't take \"{e.Short}\"."); return; }
            entry = made;
            Written.Add((e, made));
            // The game shortens a long text itself, but would show a second line.
            if (Util.Alive(made.shortDesc)) made.shortDesc.text = e.Short;
        });
        return entry;
    }

    /// <summary>"My journal has been updated", with the key that opens it.</summary>
    private static void PopUp(QuestLogEntry entry)
    {
        if (Log()?.logMessage is not { } m || !Util.Alive(m)) return;
        m.entry = entry;
        m.alphaColor = 1f;
        m.gameObject.SetActive(true);
    }
}
