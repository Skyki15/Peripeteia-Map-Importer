using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>Something made of brushes that isn't a wall: a door, a button, a lift, a ladder, water or a trigger.</summary>
internal sealed class Part
{
    public Thing Thing;
    public Area Area;
    public DoorShape Shape;
    public readonly List<Wall> Walls = new();
    /// <summary>A window: all of it in one, for what hits it.</summary>
    public Mesh Body;

    // In the game.
    public doorScript Door;
    /// <summary>The sound of a door that ends with its movement, otherwise null.</summary>
    public AudioSource Ends;
    public NavMeshObstacle Block;
    public Transform Hangs;
    public Vector3 Closed;
    public float Shown = -1f;
    public bool WasOpen, Inside, Done;
    public float Next, FireAt = -1f;
    /// <summary>How it was in the save the map started with.</summary>
    public PartKept Was;
    /// <summary>The item that opens this door or lets this button be pressed: its object's name and the one she sees.</summary>
    public (string Prefab, string Name)? Key;
    public bool HasKey;
    public float LookAt; // for the key again, not before

    public bool Is(params string[] classes) => classes.Any(Thing.Is);
    public bool IsDoor => Is("func_door", "func_door_rotating");
    public bool IsButton => Is("func_button");
    public bool IsLift => Is("func_lift");
    public bool IsBox => Is("func_container");
    public bool IsGlass => Is("func_glass"); // see Panes
    /// <summary>How many hits a window takes, 0 if it never breaks.</summary>
    public int Hits => Math.Clamp(Mathf.RoundToInt(Thing.Num("hits", 1f)), 0, 1000);
    public bool IsLadder => Is("func_ladder");
    public bool IsWater => Is("func_water", "func_water_analog");
    public bool IsMusic => Is("trigger_music");
    public bool IsTrigger => Is("trigger_once", "trigger_multiple", "trigger_hurt", "trigger_teleport", "trigger_changelevel");
}

/// <summary>
/// The doors, buttons, lifts, ladders, water and triggers of the map being played. Doors are the game's own (its door
/// script, use key and all), so NPCs open them too. The rest isn't in the game and works by our own means.
/// </summary>
internal static class Parts
{
    private static Level _level;
    private static List<Part> _all = new();
    private static readonly Dictionary<IntPtr, Part> Buttons = new(), Locked = new();
    private static readonly HashSet<Thing> Came = new();
    private static Action<List<Thing>> _arrive;
    private static Dictionary<Part, string> _names = new();

    public static bool Any => _all.Count > 0;
    public static Level Level => _level;

    public static void Clear()
    {
        _level = null;
        _all = new();
        _names = new();
        Buttons.Clear();
        Locked.Clear();
        Came.Clear();
        _arrive = null;
        Lifts.Clear();
        Walk.Clear();
        Water.Clear();
    }

    /// <summary><paramref name="arrive"/> brings in the NPCs and items that wait for a button or trigger.</summary>
    public static void Build(Level level, Transform root, Action<List<Thing>> arrive)
    {
        _level = level;
        _all = level.Parts.Where(p => !p.IsGlass).ToList();
        _arrive = arrive;
        _names = Kept.Names(_all, p => (p.Thing.Class, p.Thing.At.x, p.Thing.At.y, p.Thing.At.z));
        if (Saves.Kept is { } save) Back(save);
        if (!Any) return;
        // Lifts first: buttons and lamps can ride on them.
        foreach (var p in _all.OrderBy(p => p.IsLift ? 0 : 1))
            Util.Try($"{p.Thing.Class} at {p.Thing.Where}", () =>
            {
                if (p.IsLift) Lift(p, root);
                else if (p.IsDoor) Door(p, root);
                else if (p.IsButton) Button(p, root);
                else if (p.IsBox) Box(p, root);
                else if (p.IsLadder)
                {
                    foreach (var w in p.Walls) World.Put(w, root);
                    Walk.Ladder(p.Area);
                }
                else if (p.IsWater)
                {
                    foreach (var w in p.Walls) World.Put(w, root);
                    Walk.Water(p.Area);
                    Water.Add(p, root);
                }
            });
        Util.Try("The lamps in the lifts", () => Lights.Ride(Lifts.Under));
        int N(Func<Part, bool> what) => _all.Count(what);
        Plugin.L.LogInfo($"Parts that work: {N(p => p.IsDoor)} doors, {N(p => p.IsButton)} buttons, {N(p => p.Key is not null)} of both with a key, {N(p => p.IsLift)} lifts, {N(p => p.IsBox)} containers, {N(p => p.IsLadder)} ladders, {N(p => p.IsWater)} waters, {N(p => p.IsTrigger)} triggers.");
        var strange = _all.Where(p => !p.IsDoor && !p.IsButton && !p.IsLift && !p.IsBox && !p.IsLadder && !p.IsWater && !p.IsTrigger && !p.IsMusic).Select(p => p.Thing.Class).Distinct().ToList();
        if (strange.Count > 0) Plugin.L.LogInfo($"{level.Entry.Name}: triggers the mod doesn't know do nothing: {string.Join(", ", strange)}.");
    }

    // ------------------------------------------------------------------ saving

    /// <summary>How everything is right now, for a save.</summary>
    public static void Keep(Kept save)
    {
        float now = Time.time;
        foreach (var p in _all)
        {
            var k = new PartKept { Done = p.Done, Inside = p.Inside, Fire = p.FireAt < 0f ? -1f : Math.Max(0f, p.FireAt - now), Next = Math.Max(0f, p.Next - now) };
            if (Util.Alive(p.Door)) (k.Open, k.Locked, k.Closing) = (p.Door.open, p.Door.locked, p.Door.autoclose);
            save.Parts[_names[p]] = k;
            if (Lifts.Keep(p) is { } lift) save.Lifts[_names[p]] = lift;
        }
    }

    /// <summary>Before anything is built: how it was in the save. Doors stand as they stood from the start.</summary>
    private static void Back(Kept save)
    {
        float now = Time.time;
        int back = 0;
        foreach (var p in _all)
        {
            if (!save.Parts.TryGetValue(_names[p], out var k)) continue;
            back++;
            p.Was = k;
            p.Done = k.Done;
            p.Inside = k.Inside;
            p.FireAt = k.Fire < 0f ? -1f : now + k.Fire;
            p.Next = now + k.Next;
        }
        // NPCs, items and furniture that a trigger or a talk has called don't come a second time.
        foreach (var (t, name) in Things.Names(_level))
            if (t.Text("targetname").Length > 0 && save.Things.ContainsKey(name)) Came.Add(t);
        Plugin.L.LogInfo($"From the save: {back} of {_all.Count} doors, buttons and triggers, {Came.Count} NPCs, items and furniture already called.");
    }

    // ------------------------------------------------------------------ doors and buttons

    /// <summary>The thing itself: solid, seen, and built like the game's own doors, whose hinge is an object above the door.</summary>
    private static GameObject Leaf(Part p, Transform root, string name)
    {
        var s = p.Shape;
        var hinge = new GameObject(name + " hinge");
        hinge.transform.SetParent(root, false);
        hinge.transform.localPosition = new Vector3(s.At[0], s.At[1], s.At[2]);
        hinge.transform.localEulerAngles = new Vector3(0f, s.Yaw, 0f);
        p.Hangs = hinge.transform;
        p.Closed = hinge.transform.localPosition;

        var go = new GameObject(name) { layer = 0 };
        go.transform.SetParent(hinge.transform, false);
        var body = go.AddComponent<Rigidbody>();
        body.isKinematic = true;
        foreach (var part in s.Parts)
        {
            if (part.IsBox)
            {
                var box = go.AddComponent<BoxCollider>();
                box.center = new Vector3(part.Middle[0], part.Middle[1], part.Middle[2]);
                box.size = new Vector3(part.Size[0], part.Size[1], part.Size[2]);
                continue;
            }
            var none = new List<float>(new float[part.Points.Count]);
            var hull = go.AddComponent<MeshCollider>();
            hull.convex = true;
            hull.sharedMesh = World.MeshOf(name, part.Points, none, null, none, part.Triangles);
        }
        foreach (var w in p.Walls)
        {
            if ((w.Surface & Surface.Seen) == 0) continue;
            var seen = new GameObject(w.Name) { layer = 0 };
            seen.transform.SetParent(go.transform, false);
            seen.AddComponent<MeshFilter>().sharedMesh = w.Mesh;
            var r = seen.AddComponent<MeshRenderer>();
            r.sharedMaterial = w.Material;
            r.lightProbeUsage = LightProbeUsage.Off;
        }
        return go;
    }

    /// <summary>What makes the use key work on it, and the name the game shows.</summary>
    public static Interaction Usable(GameObject go, string name)
    {
        var f = go.AddComponent<frob>();
        f.Fullname = name;
        f.ShortName = name;
        f.LongDescription = "";
        f.frobRange = 2.5f; // as the game's own doors
        f.DetailedDescriptionRange = 2.5f;
        return go.AddComponent<Interaction>();
    }

    private static void Lift(Part p, Transform root)
    {
        LiftKept was = null;
        Saves.Kept?.Lifts.TryGetValue(_names[p], out was);
        var go = Leaf(p, Lifts.Add(p, root, was), "Lift");
        go.AddComponent<FootstepEmitter>().assignedSound = Surfaces.Of(p.Walls);
        Lifts.Ready(p, go);
    }

    /// <summary>The item in "key", which a locked door or a button needs. The editors write 0 for none.</summary>
    private static void Key(Part p)
    {
        string key = p.Thing.Text("key");
        if (key.Length == 0 || key == "0") return;
        p.Key = Things.ItemNamed(key);
        if (p.Key is not null) return;
        Plugin.L.LogWarning($"{_level.Entry.Name}: the {p.Thing.Class} at {p.Thing.Where} needs the item '{key}', which isn't there, so nobody can open it with that.");
        p.Key = (key, key);
    }

    /// <summary>Has she the key for it? The game asks in every frame she looks at it.</summary>
    private static bool Fits(Part p, bool now)
    {
        if (p.Key is not { } key || Hacks.Open(p.Thing)) return true;
        if (!now && Time.time < p.LookAt) return p.HasKey;
        p.LookAt = Time.time + 0.3f;
        return p.HasKey = Supplies.Has(key);
    }

    /// <summary>A locked door she has the key for: the game shall say that it can be opened, not that it's locked.</summary>
    public static doorScript Opens(Interaction seen) =>
        Locked.TryGetValue(seen.Pointer, out var p) && Util.Alive(p.Door) && p.Door.locked && Fits(p, false) ? p.Door : null;

    /// <summary>The use key on something, before the game does its part. With the right key a door isn't locked any more, and the game opens it.</summary>
    public static void Using(Interaction used)
    {
        // A button to hack that has a key as well: with that in her pocket there's no hacking.
        if (Buttons.TryGetValue(used.Pointer, out var b) && b.Key is not null && Hacks.Shut(b.Thing) && Fits(b, true)) Hacks.Let(b.Thing);
        if (!Locked.TryGetValue(used.Pointer, out var p) || !Util.Alive(p.Door) || !p.Door.locked) return;
        if (!Fits(p, true)) { Needs(p); return; }
        p.Door.unlockdoor();
        if (Util.Alive(p.Block)) p.Block.enabled = false;
        Sounds.Play(p.Thing.At, 0.7f, "click1", "gunclick", "WEAPON CLICK Reload Mechanism 01");
        Plugin.L.LogInfo($"She has unlocked the door at {p.Thing.Where} with '{p.Key?.Name}'.");
    }

    private static void Needs(Part p)
    {
        Say($"Locked. It needs: {p.Key?.Name}");
        Plugin.L.LogInfo($"She lacks '{p.Key?.Name}' for the {(p.IsDoor ? "door" : "button")} at {p.Thing.Where}.");
    }

    private static NavMeshObstacle Block(GameObject go, DoorShape s)
    {
        var block = go.AddComponent<NavMeshObstacle>();
        block.shape = NavMeshObstacleShape.Box;
        block.center = new Vector3((s.Min[0] + s.Max[0]) / 2, (s.Min[1] + s.Max[1]) / 2, (s.Min[2] + s.Max[2]) / 2);
        block.size = new Vector3(s.Max[0] - s.Min[0], s.Max[1] - s.Min[1], s.Max[2] - s.Min[2]);
        block.carving = true;
        block.carveOnlyStationary = true;
        return block;
    }

    private static void Door(Part p, Transform root)
    {
        var s = p.Shape;
        var go = Leaf(p, root, "Door");
        var sound = go.AddComponent<AudioSource>();
        sound.playOnAwake = false;
        sound.spatialBlend = 1f;
        sound.minDistance = 5f;
        sound.maxDistance = 60f;
        string own = p.Thing.Text("sound");
        sound.clip = (own.Length > 0 ? Music.Clip(_level, own) : null) ?? Sounds.Find("Creepy Door, Fast Metal Creak_02", "Creepy Door, Metal,Door,Medium,Impact_02", "DOORMID");
        if (p.Thing.On("sound_stop", false)) p.Ends = sound;

        var block = Block(go, s);
        // NPCs only walk around a door they can't open. The game sees to that later on, now and then.
        Key(p);
        bool open = p.Was?.Open ?? p.Thing.On("open", false), locked = p.Was?.Locked ?? (p.Thing.On("locked", false) || p.Key is not null && !open);
        block.enabled = locked && !open;
        p.Block = block;
        var d = go.AddComponent<doorScript>();
        d.Faction = "";
        d.FactionNo = -1; // nobody's: who isn't let in by it isn't let in while it's locked
        d.openingSpeed = s.Speed;
        d.openAngle = s.Slides ? 0f : s.Angle;
        d.HingeAxis = Vector3.up;
        d.locked = locked;
        d.open = open;
        d.openpercent = open ? 1f : 0f;
        p.Door = d;
        p.WasOpen = open && p.Was is not { Closing: true }; // if it was about to shut by itself, it still is
        var use = Usable(go, "Door");
        if (p.Key is not null) Locked[use.Pointer] = p;
        go.AddComponent<FootstepEmitter>().assignedSound = Surfaces.Of(p.Walls);
    }

    private static void Button(Part p, Transform root)
    {
        Key(p);
        string lift = p.Thing.Text("lift");
        var on = Lifts.Under(lift);
        if (lift.Length > 0 && on is null) Plugin.L.LogWarning($"{_level.Entry.Name}: the button at {p.Thing.Where} rides on the lift '{lift}', which isn't there.");
        var go = Leaf(p, on ?? root, "Button");
        var use = Usable(go, "Button");
        use.customInteractionName = p.Thing.Text("text", "press the button");
        Buttons[use.Pointer] = p;
        if (Hacks.Wanted(p.Thing)) Hacks.Add(p.Thing, _names[p], go, true, () => Press(p));
    }

    /// <summary>Something to search or buy from, drawn from blocks. NPCs walk around it.</summary>
    private static void Box(Part p, Transform root)
    {
        var go = Leaf(p, root, "Container");
        go.AddComponent<FootstepEmitter>().assignedSound = Surfaces.Of(p.Walls);
        Block(go, p.Shape);
        Boxes.Drawn(p.Thing, _names[p], go);
    }

    /// <summary>The use key on something of the game's kind: is it one of our buttons?</summary>
    public static void Used(Interaction used)
    {
        if (!Buttons.TryGetValue(used.Pointer, out var p) || p.Done || Time.time < p.Next) return;
        // The game has its hacking window up by now, unless she's locked out.
        if (Hacks.Shut(p.Thing) && !(p.Key is not null && Hacks.Out(p.Thing))) return;
        if (!Fits(p, true))
        {
            p.Next = Time.time + 0.3f;
            Needs(p);
            return;
        }
        Press(p);
    }

    private static void Press(Part p)
    {
        p.Next = Time.time + Math.Max(0.3f, p.Thing.Num("wait", 0.5f));
        if (p.Thing.Num("wait", 0.5f) < 0f) p.Done = true;
        Sounds.Play(Util.Alive(p.Hangs) ? p.Hangs.position : p.Thing.At, 0.7f, "click1", "gunclick", "WEAPON CLICK Reload Mechanism 01");
        p.FireAt = Time.time + Math.Max(0f, p.Thing.Num("delay", 0f));
    }

    // ------------------------------------------------------------------ every frame

    public static void Tick(Transform player)
    {
        float now = Time.time;
        bool there = Util.Alive(player);
        float x = 0f, y = 0f, z = 0f;
        if (there) { var at = player.position; (x, y, z) = (at.x, at.y, at.z); }
        foreach (var p in _all)
        {
            if (p.Door is not null) { Move(p); continue; }
            if (p.IsTrigger && there)
            {
                bool inside = p.Area.Touches(x, y - 1f, y + 0.8f, z, 0.25f);
                if (inside) Enter(p, now, !p.Inside);
                p.Inside = inside;
            }
            if (p.FireAt < 0f || now < p.FireAt) continue;
            p.FireAt = -1f;
            Say(p.Thing.Text("message"));
            Fire(p.Thing.Text("target"), p);
        }
        Lifts.Alone(player);
        Water.Tick();
    }

    private static void Move(Part p)
    {
        var d = p.Door;
        if (!Util.Alive(d)) { p.Door = null; return; }
        bool open = d.open;
        if (open && !p.WasOpen && p.Thing.Num("wait", -1f) > 0f)
        {
            // The game's own way of shutting a door behind NPCs.
            d.autoCloseTimer = p.Thing.Num("wait", -1f) + 1f / Math.Max(0.01f, p.Shape.Speed);
            d.autoclose = true;
        }
        p.WasOpen = open;
        if (p.Ends is not null) Quiet(p, d);
        if (!p.Shape.Slides) return;
        // The game's script only turns doors: for one that slides, it says how far it is, and this moves it.
        float far = Mathf.Clamp01(d.openpercent);
        if (far == p.Shown) return;
        p.Shown = far;
        p.Hangs.localPosition = p.Closed + new Vector3(p.Shape.Way[0], p.Shape.Way[1], p.Shape.Way[2]) * far;
    }

    /// <summary>The game starts a door's sound and lets it play to its end. This one is over when the door stands still.</summary>
    private static void Quiet(Part p, doorScript d)
    {
        var s = p.Ends;
        if (!Util.Alive(s)) { p.Ends = null; return; }
        bool moves = !d.stealthyOpen && (d.open ? d.openpercent < 1f : d.openpercent > 0f);
        if (moves || !s.isPlaying) { s.volume = 1f; return; }
        // Within a tenth of a second: cut off at once, it would crack.
        s.volume -= Time.unscaledDeltaTime * 10f;
        if (s.volume > 0f) return;
        s.Stop();
        s.volume = 1f;
    }

    private static void Enter(Part p, float now, bool first)
    {
        if (p.Is("trigger_hurt"))
        {
            if (now < p.Next) return;
            p.Next = now + 0.5f;
            float hurt = p.Thing.Num("dmg", p.Thing.Num("damage", 10f)) / 2f;
            var hs = GameObjects.Instance.playerHealthScript;
            if (hurt > 0f && Util.Alive(hs) && !hs.dead) hs.TakeDMG(false, Math.Max(1, Mathf.RoundToInt(hurt)), null, false, 3, false);
            return;
        }
        if (!first || p.Done || now < p.Next) return;
        p.Next = now + Math.Max(0.2f, p.Thing.Num("wait", 1f));
        if (p.Is("trigger_teleport")) Teleport(p);
        else if (p.Is("trigger_changelevel"))
        {
            p.Done = true;
            string map = p.Thing.Text("map");
            if (map.Length == 0) { Session.Leave(); return; }
            var to = Maps.Find().Find(m => m.Name.Equals(map, StringComparison.OrdinalIgnoreCase));
            if (to is null)
            {
                Plugin.L.LogWarning($"{_level.Entry.Name}: there is no map called '{map}' to go to.");
                Say($"The map '{map}' isn't there");
            }
            else Session.Go(to);
        }
        else
        {
            p.Done = p.Is("trigger_once");
            p.FireAt = now + Math.Max(0f, p.Thing.Num("delay", 0f));
        }
    }

    private static void Teleport(Part p)
    {
        string target = p.Thing.Text("target");
        var to = target.Length == 0 ? null : _level.Things.Find(t => !t.Comes && Named(t, target));
        if (to is null)
        {
            Plugin.L.LogWarning($"{_level.Entry.Name}: the teleport at {p.Thing.Where} leads to '{target}', which isn't there.");
            return;
        }
        var pm = GameObjects.Instance.playerMovement;
        if (!Util.Alive(pm)) return;
        pm.TeleportPlayer(Things.Stand(to.At), true);
        Things.Look(to.Yaw);
        // Not at once back again, if she comes out in another teleport.
        foreach (var o in _all)
            if (o.Is("trigger_teleport")) o.Next = Time.time + 1f;
        Plugin.L.LogInfo($"Teleported her to '{target}'.");
    }

    public static bool Named(Thing t, string name) => string.Equals(t.Text("targetname"), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>What a talk, a dead NPC or a taken item sets off. Like a trigger, it only opens doors and starts sounds.</summary>
    public static void SetOff(string target) => Fire(target, null);

    /// <summary>
    /// Opens the doors of this name, sends its lifts, switches its lamps, brings in its NPCs, items and furniture and plays
    /// its songs and sounds. A button also closes doors and switches sounds off again. <paramref name="by"/>: the button or
    /// trigger, or null.
    /// </summary>
    private static void Fire(string target, Part by)
    {
        if (target.Length == 0) return;
        bool button = by is { IsButton: true };
        int doors = 0;
        foreach (var p in _all)
        {
            if (p.Door is null || !Named(p.Thing, target) || !Util.Alive(p.Door)) continue;
            doors++;
            if (p.Door.locked) p.Door.unlockdoor();
            if (Util.Alive(p.Block)) p.Block.enabled = false;
            if (button || !p.Door.open) p.Door.OpenDoor();
        }
        int lifts = Lifts.SetOff(target, by), lamps = Lights.SetOff(target);
        var come = _level.Things.Where(t => t.Comes && Named(t, target) && Came.Add(t)).ToList();
        if (come.Count > 0) _arrive?.Invoke(come);
        int sounds = Music.SetOff(target, button); // after the NPCs: a song may last as long as they live
        int actions = Actions.SetOff(target);
        Plugin.L.LogInfo($"'{target}' set off: {doors} doors, {lifts} lifts, {lamps} lamps, {come.Count} NPCs, items and furniture, {sounds} songs and sounds{(actions > 0 ? $", {actions} actions" : "")}.");
        Journal.SetOff(target);
        if (doors + lifts == 0 && !Journal.Waits(target) && !_level.Things.Exists(t => Named(t, target))) Plugin.L.LogWarning($"{_level.Entry.Name}: nothing is called '{target}'.");
    }

    /// <summary>A line of text where the game says that it has saved.</summary>
    private static void Say(string text)
    {
        if (text.Length > 0) Saves.Say(text);
    }
}

/// <summary>Sounds of the game's own, by name. Only those that are loaded can be used.</summary>
internal static class Sounds
{
    private static readonly Dictionary<string, AudioClip> Known = new();
    private static AudioSource _voice;

    public static void Clear() => Known.Clear();

    private static void Look()
    {
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioClip>()))
        {
            var c = o?.TryCast<AudioClip>();
            if (Util.Alive(c)) Known.TryAdd(c.name, c);
        }
    }

    public static AudioClip Find(params string[] names)
    {
        if (Known.Count == 0) Look();
        foreach (var n in names)
            if (Known.TryGetValue(n, out var c) && Util.Alive(c)) return c;
        Plugin.L.LogInfo($"Sound: none of {string.Join(", ", names)} is loaded.");
        return null;
    }

    /// <summary>One of the game's own by its name, or null.</summary>
    public static AudioClip Own(string name)
    {
        if (Known.Count == 0) Look();
        if (Known.TryGetValue(name, out var c) && Util.Alive(c)) return c;
        foreach (var (n, o) in Known)
            if (n.Trim().Equals(name, StringComparison.OrdinalIgnoreCase) && Util.Alive(o)) return o;
        return null;
    }

    /// <summary>The volume slider her own sounds are under.</summary>
    public static void Match(AudioSource s)
    {
        var pm = GameObjects.Instance.playerMovement;
        if (Util.Alive(pm) && Util.Alive(pm.jumpSource)) s.outputAudioMixerGroup = pm.jumpSource.outputAudioMixerGroup;
    }

    public static void Play(Vector3 at, float volume, params string[] names) => Util.Try("A sound", () =>
    {
        var clip = Find(names);
        if (clip is null) return;
        if (!Util.Alive(_voice))
        {
            _voice = new GameObject("Map sound").AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.spatialBlend = 1f;
            _voice.minDistance = 4f;
            _voice.maxDistance = 40f;
        }
        Match(_voice);
        _voice.transform.position = at;
        _voice.clip = clip;
        _voice.volume = volume;
        _voice.Play();
    });
}
