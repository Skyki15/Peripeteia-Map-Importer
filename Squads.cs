using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// NPCs with the same "squad" in the map. Squads are the game's own, it only knows them by numbers: whoever hurts one of
/// them has all of them against her (squadAIController.hatePlayer), and who sees her tells the others where she is. An NPC
/// without one, number 0, stands for itself.
/// </summary>
internal static class Squads
{
    private sealed class Member
    {
        public Thing Thing;
        public string Name;
        public int Number;
        public GameObject Go;
        public EnemyController Npc;
    }

    private static readonly List<Member> All = new();
    private static readonly Dictionary<int, int> Against = new(); // how many of a squad the log knows to be against her
    private static float _look;

    public static void Clear()
    {
        All.Clear();
        Against.Clear();
        _look = 0f;
    }

    /// <summary>
    /// The number of a squad, 0 for none. From its name alone, so that it's the same after loading a save, whatever has been
    /// changed in the map since. Far from those the game gives its own.
    /// </summary>
    public static int Number(string name)
    {
        name = name.Trim().ToLowerInvariant();
        if (name.Length == 0 || name == "0") return 0;
        uint h = 2166136261;
        foreach (char c in name) h = (h ^ c) * 16777619;
        return 100000 + (int)(h % 2000000000);
    }

    /// <summary>Puts an NPC of the map into its squad, one that is about to start or one from a save.</summary>
    public static void Join(Thing t, GameObject go, EnemyController ec)
    {
        string name = t.Text("squad");
        int n = Number(name);
        if (n == 0 || !Util.Alive(ec)) return;
        // One from a save has started already, and may be on the list under another number.
        bool listed = Util.Alive(ec.squadController);
        if (listed) Util.Try("Leaving a squad", ec.removeFromSquad);
        ec.squad = n;
        if (listed) ec.readdToSquad();
        All.Add(new Member { Thing = t, Name = name, Number = n, Go = go, Npc = ec });
    }

    /// <summary>Has she the squad of this NPC against her already? Then those who come later are, too.</summary>
    public static bool Angry(Thing t)
    {
        int n = Number(t.Text("squad"));
        return n != 0 && All.Exists(m => m.Number == n && !Things.Dead(m.Go) && m.Npc.squadHatesPlayer);
    }

    /// <summary>Says which squads there are, and where the map contradicts itself.</summary>
    public static void Tell(string map, List<Thing> npcs)
    {
        var squads = npcs.Where(t => Number(t.Text("squad")) != 0).GroupBy(t => Number(t.Text("squad"))).ToList();
        if (squads.Count == 0) return;
        Plugin.L.LogInfo($"Squads: {string.Join(", ", squads.Select(s => $"'{s.First().Text("squad")}' {s.Count()} NPCs"))}.");
        foreach (var s in squads)
        {
            int calm = s.Count(t => !Things.Hostile(t));
            if (calm > 0 && calm < s.Count())
                Plugin.L.LogWarning($"{map}: in the squad '{s.First().Text("squad")}' {s.Count() - calm} NPCs attack her from the start (\"hostile\" 1), so the other {calm} do, too.");
        }
    }

    public static void Tick()
    {
        if (All.Count == 0 || Time.time < _look) return;
        _look = Time.time + 0.25f;
        All.RemoveAll(m => Things.Dead(m.Go) || !Util.Alive(m.Npc));
        foreach (var s in All.GroupBy(m => m.Number))
        {
            int against = 0;
            foreach (var m in s)
            {
                if (!m.Npc.squadHatesPlayer) continue;
                against++;
                // The game only ends the talks of the one she has hurt.
                if (m.Npc.friendly && Talks.Wants(m.Thing)) Util.Try("Ending an NPC's talks", m.Npc.becomeHostile);
            }
            if (against <= Against.GetValueOrDefault(s.Key)) continue;
            Against[s.Key] = against;
            Plugin.L.LogInfo($"Squad '{s.First().Name}': {against} of {s.Count()} are against her.");
        }
    }
}
