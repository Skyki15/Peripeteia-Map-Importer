using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>Something made of brushes that isn't a wall: a door, a button, a ladder, water or a trigger.</summary>
internal sealed class Part
{
    public Thing Thing;
    public Area Area;
    public DoorShape Shape;
    public readonly List<Wall> Walls = new();

    // In the game.
    public doorScript Door;
    public NavMeshObstacle Block;
    public Transform Hangs;
    public Vector3 Closed;
    public float Shown = -1f;
    public bool WasOpen, Inside, Done;
    public float Next, FireAt = -1f;
    /// <summary>How it was in the save the map started with.</summary>
    public PartKept Was;

    public bool Is(params string[] classes) => classes.Any(Thing.Is);
    public bool IsDoor => Is("func_door", "func_door_rotating");
    public bool IsButton => Is("func_button");
    public bool IsLadder => Is("func_ladder");
    public bool IsWater => Is("func_water", "func_water_analog");
    public bool IsTrigger => Is("trigger_once", "trigger_multiple", "trigger_hurt", "trigger_teleport", "trigger_changelevel");
}

/// <summary>
/// The doors, buttons, ladders, water and triggers of the map being played. Doors are the game's own (its door script,
/// use key and all), so NPCs open them too. The rest isn't in the game and works by our own means.
/// </summary>
internal static class Parts
{
    private static Level _level;
    private static List<Part> _all = new();
    private static readonly Dictionary<IntPtr, Part> Buttons = new();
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
        Came.Clear();
        _arrive = null;
        Walk.Clear();
        Water.Clear();
    }

    /// <summary><paramref name="arrive"/> brings in the NPCs and items that wait for a button or trigger.</summary>
    public static void Build(Level level, Transform root, Action<List<Thing>> arrive)
    {
        _level = level;
        _all = level.Parts;
        _arrive = arrive;
        _names = Kept.Names(_all, p => (p.Thing.Class, p.Thing.At.x, p.Thing.At.y, p.Thing.At.z));
        if (Saves.Kept is { } save) Back(save);
        if (!Any) return;
        foreach (var p in _all)
            Util.Try($"{p.Thing.Class} at {p.Thing.Where}", () =>
            {
                if (p.IsDoor) Door(p, root);
                else if (p.IsButton) Button(p, root);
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
        int N(Func<Part, bool> what) => _all.Count(what);
        Plugin.L.LogInfo($"Parts that work: {N(p => p.IsDoor)} doors, {N(p => p.IsButton)} buttons, {N(p => p.IsLadder)} ladders, {N(p => p.IsWater)} waters, {N(p => p.IsTrigger)} triggers.");
        var strange = _all.Where(p => !p.IsDoor && !p.IsButton && !p.IsLadder && !p.IsWater && !p.IsTrigger).Select(p => p.Thing.Class).Distinct().ToList();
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
        // NPCs and items that a trigger or a talk has called don't come a second time.
        foreach (var (t, name) in Things.Names(_level))
            if (t.Text("targetname").Length > 0 && save.Things.ContainsKey(name)) Came.Add(t);
        Plugin.L.LogInfo($"From the save: {back} of {_all.Count} doors, buttons and triggers, {Came.Count} NPCs and items already called.");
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
    private static Interaction Usable(GameObject go, string name)
    {
        var f = go.AddComponent<frob>();
        f.Fullname = name;
        f.ShortName = name;
        f.LongDescription = "";
        f.frobRange = 2.5f; // as the game's own doors
        f.DetailedDescriptionRange = 2.5f;
        return go.AddComponent<Interaction>();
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
        sound.clip = Sounds.Find("Creepy Door, Fast Metal Creak_02", "Creepy Door, Metal,Door,Medium,Impact_02", "DOORMID");

        var block = go.AddComponent<NavMeshObstacle>();
        block.shape = NavMeshObstacleShape.Box;
        block.center = new Vector3((s.Min[0] + s.Max[0]) / 2, (s.Min[1] + s.Max[1]) / 2, (s.Min[2] + s.Max[2]) / 2);
        block.size = new Vector3(s.Max[0] - s.Min[0], s.Max[1] - s.Min[1], s.Max[2] - s.Min[2]);
        block.carving = true;
        block.carveOnlyStationary = true;
        // NPCs only walk around a door they can't open. The game sees to that later on, now and then.
        bool open = p.Was?.Open ?? p.Thing.On("open", false), locked = p.Was?.Locked ?? p.Thing.On("locked", false);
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
        Usable(go, "Door");
        go.AddComponent<FootstepEmitter>().assignedSound = Surfaces.Of(p.Walls);
    }

    private static void Button(Part p, Transform root)
    {
        var go = Leaf(p, root, "Button");
        var use = Usable(go, "Button");
        use.customInteractionName = p.Thing.Text("text", "press the button");
        Buttons[use.Pointer] = p;
    }

    /// <summary>The use key on something of the game's kind: is it one of our buttons?</summary>
    public static void Used(Interaction used)
    {
        if (!Buttons.TryGetValue(used.Pointer, out var p) || p.Done || Time.time < p.Next) return;
        p.Next = Time.time + Math.Max(0.3f, p.Thing.Num("wait", 0.5f));
        if (p.Thing.Num("wait", 0.5f) < 0f) p.Done = true;
        Sounds.Play(p.Thing.At, 0.7f, "click1", "gunclick", "WEAPON CLICK Reload Mechanism 01");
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
            Fire(p.Thing.Text("target"), p.IsButton);
        }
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
        if (!p.Shape.Slides) return;
        // The game's script only turns doors: for one that slides, it says how far it is, and this moves it.
        float far = Mathf.Clamp01(d.openpercent);
        if (far == p.Shown) return;
        p.Shown = far;
        p.Hangs.localPosition = p.Closed + new Vector3(p.Shape.Way[0], p.Shape.Way[1], p.Shape.Way[2]) * far;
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
        var to = target.Length == 0 ? null : _level.Things.Find(t => !t.Is("npc") && !t.Is("item") && Named(t, target));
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

    private static bool Named(Thing t, string name) => string.Equals(t.Text("targetname"), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>What a talk sets off. Like a trigger, it only opens doors.</summary>
    public static void SetOff(string target) => Fire(target, false);

    /// <summary>Opens the doors of this name and brings in the NPCs and items of this name. A button also closes doors again.</summary>
    private static void Fire(string target, bool button)
    {
        if (target.Length == 0) return;
        int doors = 0;
        foreach (var p in _all)
        {
            if (p.Door is null || !Named(p.Thing, target) || !Util.Alive(p.Door)) continue;
            doors++;
            if (p.Door.locked) p.Door.unlockdoor();
            if (Util.Alive(p.Block)) p.Block.enabled = false;
            if (button || !p.Door.open) p.Door.OpenDoor();
        }
        var come = _level.Things.Where(t => (t.Is("npc") || t.Is("item")) && Named(t, target) && Came.Add(t)).ToList();
        if (come.Count > 0) _arrive?.Invoke(come);
        Plugin.L.LogInfo($"'{target}' set off: {doors} doors, {come.Count} NPCs and items.");
        if (doors == 0 && !_level.Things.Exists(t => Named(t, target))) Plugin.L.LogWarning($"{_level.Entry.Name}: nothing is called '{target}'.");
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

    public static AudioClip Find(params string[] names)
    {
        if (Known.Count == 0)
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<AudioClip>()))
            {
                var c = o?.TryCast<AudioClip>();
                if (Util.Alive(c)) Known.TryAdd(c.name, c);
            }
        foreach (var n in names)
            if (Known.TryGetValue(n, out var c) && Util.Alive(c)) return c;
        Plugin.L.LogInfo($"Sound: none of {string.Join(", ", names)} is loaded.");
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
