using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// Papers and books with something to read (the entity "note"). Reading is the game's own: its window, and the page of notes
/// in her journal, where it writes down everything she has opened. Its saves only know the papers of its own levels, so ours
/// are put back on that page after loading.
/// </summary>
internal static class Notes
{
    private const int Largest = 26, Smallest = 14; // letters: as on the game's own papers, and for a long text
    private const float Pause = 0.2f; // seconds in which one press of the use key doesn't count twice

    private static readonly Dictionary<IntPtr, (Thing Thing, newspaper Paper)> All = new();
    private static readonly List<Thing> Read = new(); // in that order
    private static Dictionary<Thing, string> _names = new();
    private static Thing _open;
    private static newspaper _paper;
    private static int _since;
    private static float _quiet, _look;

    public static void Clear()
    {
        All.Clear();
        Read.Clear();
        _names = new();
        _open = null;
        _paper = null;
        _quiet = _look = 0f;
    }

    public static void Build(Level level) => _names = Things.Names(level);

    /// <summary>Such a paper is in the level now.</summary>
    public static void Add(Thing t, newspaper paper, Interaction use) => All[use.Pointer] = (t, paper);

    // ------------------------------------------------------------------ reading

    /// <summary>The use key on something. False: it isn't a paper.</summary>
    public static bool Used(Interaction used)
    {
        if (!All.TryGetValue(used.Pointer, out var n)) return false;
        if (Time.unscaledTime < _quiet) return true;
        // Any key puts a paper away, and that one must not open it again right away.
        if (_open is not null) Close();
        else Open(n.Thing, n.Paper);
        return true;
    }

    private static void Open(Thing t, newspaper paper)
    {
        paper.readobject();
        var letters = paper.TextObject;
        letters.resizeTextMinSize = Smallest;
        letters.resizeTextMaxSize = Largest;
        letters.resizeTextForBestFit = true;
        (_open, _paper, _since) = (t, paper, Time.frameCount);
        _quiet = Time.unscaledTime + Pause;
        Plugin.L.LogInfo($"She reads '{t.Text("title", "Note")}'.");
    }

    /// <summary>She has read it: what it sets off comes now, when she sees the level again, and only the first time.</summary>
    private static void Close()
    {
        var t = _open;
        _paper.on = false;
        if (Util.Alive(_paper.UIObject)) _paper.UIObject.SetActive(false);
        _open = null;
        _paper = null;
        _quiet = Time.unscaledTime + Pause;
        if (Read.Contains(t)) return;
        Read.Add(t);
        if (t.Text("target") is { Length: > 0 } target) Parts.SetOff(target);
    }

    public static void Tick()
    {
        // The game looks for a key only fifty times a second, and misses many of them.
        if (_open is not null && (!_paper.on || Input.anyKeyDown && Time.frameCount > _since)) Close();
        if (Read.Count == 0 || Time.unscaledTime < _look) return;
        _look = Time.unscaledTime + 0.5f;
        // The game empties the page when it loads, and that may take a moment longer than the rest.
        if (Page() is { readableLogGameObjects: { Count: 0 } }) Util.Try("Her notes", Write);
    }

    // ------------------------------------------------------------------ the page in her journal, and saves

    private static QuestLog Page()
    {
        var all = GameObjects.Instance;
        var log = Util.Alive(all) ? all.questLog : null;
        return Util.Alive(log) && Util.Alive(log.ReadableItem) ? log : null;
    }

    private static void Write()
    {
        if (Page() is not { } log) return;
        foreach (var t in Read)
            if (All.Values.FirstOrDefault(n => n.Thing == t).Paper is { } paper && Util.Alive(paper)) log.addReadable(paper, paper.GetComponent<frob>());
    }

    public static void Keep(Kept save) => save.Notes.AddRange(Read.Select(t => _names[t]));

    /// <summary>The game has loaded a save, and the papers lie in the level again.</summary>
    public static void Restore()
    {
        if (Saves.Kept is not { } save || save.Notes.Count == 0) return;
        foreach (var name in save.Notes)
            if (_names.FirstOrDefault(n => n.Value == name).Key is { } t && !Read.Contains(t)) Read.Add(t);
        Write();
        Plugin.L.LogInfo($"Notes from the save: she has read {Read.Count}.");
    }
}
