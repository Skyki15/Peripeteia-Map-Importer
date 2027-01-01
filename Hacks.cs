using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// What she can hack: the game's computer, and buttons drawn from blocks, if the map gives them a "password". Typing it
/// against the clock, the tries and the lock out are the game's own; this only watches what comes of it.
/// </summary>
internal static class Hacks
{
    private sealed class Hack
    {
        public Thing Thing;
        /// <summary>What it's called in a save.</summary>
        public string Name;
        public Hackable Is;
        public Interaction Use;
        /// <summary>What happens when she's in.</summary>
        public Action Opens;
        /// <summary>From then on it's an ordinary button.</summary>
        public bool Button;
        public bool Open, Out;
        /// <summary>When it gets its name once more.</summary>
        public float Again;
        public string Where => $"{(Button ? "button" : "computer")} at {Thing.Where}";
    }

    /// <summary>The game's own standard: with exactly this it counts two seconds for every letter instead, if that's more.</summary>
    private const float Standard = 6f;
    private const int Tries = 2;

    private static readonly List<Hack> All = new();

    public static void Clear() => All.Clear();

    /// <summary>Has the map a password for this?</summary>
    public static bool Wanted(Thing t) => t.Text("password").Length > 0;

    /// <summary>
    /// The words she has to type, one after another. The game's keys are the letters from A to Z and the digits: with any
    /// other in a password it would wait for a key that isn't there.
    /// </summary>
    public static List<string> Words(string password)
    {
        var words = new List<string>();
        foreach (string word in password.Replace("ß", "ss").Normalize(NormalizationForm.FormD).Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            string keys = new(word.Where(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9').ToArray());
            if (keys.Length > 0) words.Add(keys);
        }
        return words;
    }

    /// <summary>Before it has started: this can be hacked now. <paramref name="opens"/>: what happens then.</summary>
    public static void Add(Thing t, string name, GameObject go, bool button, Action opens)
    {
        var h = new Hack { Thing = t, Name = name, Button = button, Opens = opens, Use = go.GetComponent<Interaction>() };
        All.Add(h);
        (bool Open, int Tries)? was = Saves.Kept is { } save && save.Hacks.TryGetValue(name, out var k) ? k : null;
        h.Open = was is { Open: true };
        Label(h);
        if (h.Open && button && !Once(h)) return;

        var words = Words(t.Text("password"));
        if (words.Count == 0)
        {
            Plugin.L.LogWarning($"The password '{t.Text("password")}' of the {h.Where} has no letter from A to Z and no digit. It's 'password' now.");
            words.Add("password");
        }
        var has = go.GetComponent<Hackable>();
        h.Is = Util.Alive(has) ? has : go.AddComponent<Hackable>();
        h.Is.passwords = words.ToArray();
        h.Is.tries = was?.Tries ?? Math.Max(1, Mathf.RoundToInt(t.Num("tries", Tries)));
        float time = t.Num("time", 0f);
        h.Is.timetillockout = time <= 0f ? Standard : time == Standard ? Standard + 0.01f : time;
        h.Is.unlocked = h.Open;
        h.Is.attachedDoor = null;
        h.Is.Triggers ??= new(0);
        h.Is.activateTriggersOnSaveLoad = false;
        h.Out = !h.Open && h.Is.tries <= 0;
    }

    /// <summary>What she sees above it. When she has no tries left, the game calls it "Terminal (Security Lock Out)".</summary>
    private static void Label(Hack h)
    {
        if (!Util.Alive(h.Use)) return;
        var f = h.Use.GetComponent<frob>();
        if (Util.Alive(f)) f.Fullname = f.ShortName = h.Thing.Text("title", "Terminal");
    }

    /// <summary>One that works only once goes on saying "Access Granted", like the game's.</summary>
    private static bool Once(Hack h) => !h.Button || h.Thing.Num("wait", 0f) < 0f;

    private static Hack Of(Thing t) => All.Find(h => ReferenceEquals(h.Thing, t));

    /// <summary>It has a password, and she isn't in yet.</summary>
    public static bool Shut(Thing t) => Of(t) is { Open: false };

    /// <summary>It had a password, and she got past it.</summary>
    public static bool Open(Thing t) => Of(t) is { Open: true };

    /// <summary>She has no tries left.</summary>
    public static bool Out(Thing t) => Of(t) is { Open: false, Out: true };

    /// <summary>She has the item for it, so there's nothing to hack.</summary>
    public static void Let(Thing t)
    {
        if (Of(t) is not { Open: false } h) return;
        In(h);
        Plugin.L.LogInfo($"She needn't hack the {h.Where}: she has the item for it.");
    }

    private static void In(Hack h)
    {
        h.Open = true;
        if (Util.Alive(h.Is)) h.Is.unlocked = true;
        Label(h);
        h.Again = Time.time + 2f;
        if (!Once(h) && Util.Alive(h.Use)) h.Use.hack = null; // or the game would say "Access Granted" for ever
    }

    public static void Tick()
    {
        // What she sets off may bring in another one.
        for (int i = 0; i < All.Count; i++)
        {
            var h = All[i];
            if (h.Open && h.Again > 0f && Time.time >= h.Again)
            {
                // Who closes the window right after the last try has worked gets the name for locked out from the game.
                h.Again = 0f;
                Label(h);
            }
            if (h.Open || !Util.Alive(h.Is)) continue;
            if (h.Is.unlocked)
            {
                In(h);
                Plugin.L.LogInfo($"She has hacked the {h.Where}.");
                Util.Try("What was hacked", h.Opens);
            }
            else if (h.Is.tries <= 0 && !h.Out)
            {
                h.Out = true;
                Plugin.L.LogInfo($"The {h.Where} has locked her out.");
                Util.Try("The alarm of a computer", () => Parts.SetOff(h.Thing.Text("alarm")));
            }
        }
    }

    public static void Keep(Kept save)
    {
        foreach (var h in All) save.Hacks[h.Name] = (h.Open, Util.Alive(h.Is) ? h.Is.tries : 0);
    }
}
