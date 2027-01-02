using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// The entity "action": when its name is set off, something happens to an NPC. It dies, it's somewhere else from then
/// on, or it attacks her. Without an NPC of its own it's about the one she talks to.
/// </summary>
internal static class Actions
{
    private const string Die = "die", Teleport = "teleport", Attack = "hostile";

    private static Level _level;
    private static readonly List<(Thing Action, Thing Npc)> Due = new();

    public static void Clear()
    {
        _level = null;
        Due.Clear();
    }

    public static bool Is(Thing t) => t.Is("action");

    private static string What(Thing action) => action.Text("do", Die).ToLowerInvariant();

    /// <summary>Says what can't work in the map.</summary>
    public static void Read(Level level)
    {
        _level = level;
        var all = level.Things.Where(Is).ToList();
        foreach (var a in all)
        {
            void Problem(string what) => Plugin.L.LogWarning($"{level.Entry.Name}: the action at {a.Where} {what}.");
            string npc = a.Text("npc"), name = a.Text("targetname");
            if (name.Length == 0) Problem("has no name (targetname), so nothing can set it off");
            if (npc.Length > 0 && Npcs(npc).Count == 0) Problem($"is about the NPC '{npc}', but none has that targetname");
            if (What(a) is not (Die or Teleport or Attack)) Problem($"should do '{a.Text("do")}', but there is only {Die}, {Teleport} and {Attack}");
            if (What(a) == Teleport && Place(a) is null) Problem($"leads to '{a.Text("to")}', but no info_teleport_destination is called that");
        }
        if (all.Count > 0) Plugin.L.LogInfo($"Actions: {all.Count(a => What(a) == Die)} that kill an NPC, {all.Count(a => What(a) == Teleport)} that put one somewhere else, {all.Count(a => What(a) == Attack)} that turn one against her.");
    }

    private static List<Thing> Npcs(string name) => _level.Things.Where(t => t.Is("npc") && Parts.Named(t, name)).ToList();

    private static Thing Place(Thing action)
    {
        string to = action.Text("to");
        return to.Length == 0 ? null : _level.Things.Find(t => t.Is("info_teleport_destination") && Parts.Named(t, to));
    }

    /// <summary>An answer, trigger or button has called this name. How many actions have it.</summary>
    public static int SetOff(string target)
    {
        if (_level is null) return 0;
        int n = 0;
        foreach (var a in _level.Things)
        {
            if (!Is(a) || !Parts.Named(a, target)) continue;
            n++;
            string name = a.Text("npc");
            var npcs = name.Length > 0 ? Npcs(name) : Talks.With is { } one ? new List<Thing> { one } : new();
            if (npcs.Count == 0) Plugin.L.LogWarning($"{_level.Entry.Name}: the action '{target}' has nobody it is about. Without an \"npc\" it has to be set off by a talk.");
            foreach (var npc in npcs) Due.Add((a, npc));
        }
        return n;
    }

    /// <summary>Nothing happens to the one she's talking to before they are done.</summary>
    public static void Tick()
    {
        for (int i = 0; i < Due.Count; i++)
        {
            var (action, npc) = Due[i];
            if (Talks.On && Talks.With == npc) continue;
            Due.RemoveAt(i--);
            Util.Try($"The action '{action.Text("targetname")}'", () => Do(action, npc));
        }
    }

    private static void Do(Thing action, Thing npc)
    {
        string who = $"'{npc.Text("title", npc.Text("name", "Basic Rifleman"))}'", name = action.Text("targetname");
        void Tell(string what) => Plugin.L.LogInfo($"Action '{name}': {who} {what}.");
        int at = Things.Placed.FindIndex(p => p.Thing == npc);
        if (at < 0) { Tell("isn't there yet"); return; }
        var go = Things.Placed[at].Go;
        if (Things.Dead(go)) { Tell("is dead already"); return; }
        if (What(action) == Die)
        {
            // What the game does itself where somebody takes their own life: nobody gets the blame for it.
            go.GetComponentInChildren<HealthScript>(true).ForceDeath();
            Tell("dies");
        }
        else if (What(action) == Attack)
        {
            var ec = go.GetComponentInChildren<EnemyController>(true);
            if (!Util.Alive(ec)) { Tell("can't fight"); return; }
            if (ec.squadHatesPlayer && !ec.friendly) { Tell("is against her already"); return; }
            ec.becomeHostileToPlayer(); // and the whole squad
            if (ec.friendly) ec.becomeHostile(); // no more talks
            Tell("is against her now");
        }
        else if (What(action) == Teleport && Place(action) is { } to)
            Tell(Things.Move(_level, npc, go, to) ? $"is at '{to.Text("targetname")}' now" : $"can't be put at '{to.Text("targetname")}'");
    }
}
