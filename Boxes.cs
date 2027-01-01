using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// What she can search or buy from: furniture with "items" in it, containers drawn from blocks (func_container), and NPCs
/// that sell something. The window, taking, putting in, paying and selling are the game's own. Every container is an
/// object of ours that is there before the game loads a save: the game writes down which one an item is in, but only
/// finds it again if it is, so what was in each is remembered here as well.
/// </summary>
internal static class Boxes
{
    private sealed class Box
    {
        public Thing Thing;
        /// <summary>What it's called in a save.</summary>
        public string Name;
        /// <summary>The key with what is in it, and whether that has to be paid for.</summary>
        public string Key;
        public bool Shop;
        public container Is;
        /// <summary>What she sees of it. It may come later, and it may break.</summary>
        public GameObject Seen;
        public bool There, Filled, Opened;
        public Vector3 At;
        public bool Trader => Key == "sells";
    }

    private static readonly List<Box> All = new();
    private static readonly Dictionary<IntPtr, Box> Uses = new(); // by the Interaction of what she sees
    private static Transform _root;
    private static string _map;
    private static Box _open; // a shop that opens as soon as the talk is over
    private static UIConversationPanel _talk;
    private static int _waited;
    private static float _look;

    public static void Clear()
    {
        All.Clear();
        Uses.Clear();
        _root = null;
        _map = null;
        _open = null;
        _talk = null;
        _waited = 0;
        _look = 0f;
    }

    /// <summary>Has this NPC something to sell?</summary>
    public static bool Sells(Thing t) => t.Is("npc") && t.Text("sells").Length > 0;

    // ------------------------------------------------------------------ the containers

    /// <summary>Before the game loads anything: the containers of furniture and traders, empty for now.</summary>
    public static void Build(Level level, Transform root)
    {
        _root = root;
        _map = level.Entry.Name;
        var names = Things.Names(level);
        foreach (var t in level.Things)
        {
            if (Sells(t)) Make(t, names[t], "sells", true);
            else if (t.Is("furniture") && (t.Text("items").Length > 0 || t.On("shop", false))) Make(t, names[t], "items", t.On("shop", false));
        }
    }

    private static Box Make(Thing t, string name, string key, bool shop)
    {
        var b = new Box { Thing = t, Name = name, Key = key, Shop = shop, At = t.At };
        // The game finds it by its name, in which a slash would stand for a step down.
        var go = new GameObject("Box " + name.Replace('/', ' '));
        go.transform.SetParent(_root, false);
        go.transform.position = t.At;
        b.Is = go.AddComponent<container>();
        b.Is.isShop = shop;
        b.Is.lootTransform = go.transform;
        b.Is.onStart(false); // only makes the empty list: nothing is in it yet
        Label(go, t.Text("title", shop ? "Shop" : "Container"));
        All.Add(b);
        return b;
    }

    /// <summary>What stands above the open window.</summary>
    private static void Label(GameObject go, string name)
    {
        var f = go.GetComponent<frob>();
        if (!Util.Alive(f)) f = go.AddComponent<frob>();
        f.Fullname = f.ShortName = name;
        f.LongDescription = "";
    }

    /// <summary>A container drawn from blocks: it's there from the start.</summary>
    public static void Drawn(Thing t, string name, GameObject seen)
    {
        var b = Make(t, name, "items", t.On("shop", false));
        Show(b, seen);
    }

    /// <summary>This piece of furniture or NPC is in the level now. If it has something to look for or to buy, she can.</summary>
    public static void Come(Thing t, GameObject go)
    {
        if (All.Find(b => b.Thing == t) is not { } box || !Util.Alive(go)) return;
        if (!box.Trader) { Show(box, go); return; }
        box.Seen = go;
        box.There = true;
        var ec = go.GetComponentInChildren<EnemyController>(true);
        var body = Util.Alive(ec) ? ec.gameObject : go;
        box.Is.lootTransform = body.transform;
        if (body.GetComponent<frob>() is { } f && Util.Alive(f)) Label(box.Is.gameObject, f.Fullname); // the name the talk has given it
    }

    /// <summary>The use key on what she sees opens the container.</summary>
    private static void Show(Box b, GameObject seen)
    {
        b.Seen = seen;
        b.There = true;
        b.At = seen.transform.position;
        b.Is.lootTransform = seen.transform;
        var f = seen.GetComponent<frob>();
        string title = b.Thing.Text("title");
        if (title.Length == 0) title = Util.Alive(f) && !string.IsNullOrWhiteSpace(f.Fullname) ? f.Fullname.Trim() : b.Shop ? "Shop" : b.Thing.Text("name", "Container");
        Label(b.Is.gameObject, title);
        foreach (var part in Surfaces(seen))
        {
            f = part.GetComponent<frob>();
            var use = part.GetComponent<Interaction>();
            if (!Util.Alive(use)) use = Util.Alive(f) ? part.AddComponent<Interaction>() : Parts.Usable(part, title);
            f = part.GetComponent<frob>();
            f.Fullname = f.ShortName = title;
            f.frobRange = Mathf.Max(f.frobRange, 2.5f); // some of the game's furniture isn't there to be used
            use.onStart(); // it looks for a container of its own then, and mustn't do that later on
            use.containerAction = b.Is;
            if (b.Shop) use.customInteractionName = "buy something";
            Uses[use.Pointer] = b;
        }
    }

    /// <summary>The use key works on exactly the object she looks at: the thing itself, or what it's put together from.</summary>
    private static List<GameObject> Surfaces(GameObject seen)
    {
        var those = new List<GameObject>();
        if (Util.Alive(seen.GetComponent<Collider>())) those.Add(seen);
        else
            foreach (var c in seen.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger && !those.Exists(o => o.Pointer == c.gameObject.Pointer)) those.Add(c.gameObject);
        if (those.Count == 0) those.Add(seen);
        return those;
    }

    // ------------------------------------------------------------------ what is in them

    /// <summary>Fills everything that is there and new. What a save knows is filled already, see Restore.</summary>
    public static void Stock()
    {
        var those = All.Where(b => b.There && !b.Filled).ToList();
        if (those.Count == 0) return;
        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int put = 0;
        foreach (var b in those)
        {
            b.Filled = true;
            foreach (var (name, count) in Goods.Read(b.Thing.Text(b.Key), n => Things.ItemOf(n) is not null))
            {
                if (Things.ItemOf(name) is not { } kind) { unknown.Add(name); continue; }
                for (int i = 0; i < count; i++)
                    if (Util.Try("Putting an item into a container", () => PutIn(b, Object.Instantiate(kind.Cast<Object>()).Cast<GameObject>().GetComponent<ItemInfo>()))) put++;
            }
        }
        Plugin.L.LogInfo($"Containers: {those.Count(b => !b.Shop)} to search, {those.Count(b => b.Shop)} shops, {put} items in them.");
        Unknown(unknown);
    }

    private static void Unknown(ICollection<string> names)
    {
        if (names.Count > 0) Plugin.L.LogWarning($"{_map}: no item called {string.Join(", ", names)}. Several items are written with ; between them, and 3x Medkit for three.");
    }

    /// <summary>In the steps in which the game fills its own containers.</summary>
    private static void PutIn(Box b, ItemInfo item)
    {
        var go = item.gameObject;
        if (!go.activeSelf) go.SetActive(true);
        item.transform.position = Vector3.down * 1000f;
        var body = go.GetComponent<Rigidbody>();
        if (Util.Alive(body)) body.isKinematic = true;
        item.onStart();
        item.storageContainer = b.Is;
        item.storageContainerPath = SaveVersionController.getPath(b.Is.transform);
        item.storageContainerIsShop = b.Shop;
        if (Util.Alive(item.shootScript)) item.shootScript.detachHipElement(true);
        item.transform.SetParent(GameObjects.Instance.ItemParent, true);
        if (!b.Is.objectsContained.Contains(item)) b.Is.addItem(item);
    }

    /// <summary>What an NPC carries besides its own things ("items"), to be found on its body. Before it starts.</summary>
    public static void Pockets(Thing t, EnemyController ec)
    {
        string items = t.Text("items");
        if (items.Length == 0 || !Util.Alive(ec)) return;
        var inv = ec.GetComponentInChildren<EnemyInventory>(true);
        if (!Util.Alive(inv))
        {
            Plugin.L.LogWarning($"{_map}: '{t.Text("name")}' at {t.Where} is a kind of NPC that can't carry anything.");
            return;
        }
        inv.enemyInventory ??= new();
        var unknown = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int put = 0;
        foreach (var (name, count) in Goods.Read(items, n => Things.ItemOf(n) is not null))
        {
            if (Things.ItemOf(name) is not { } kind) { unknown.Add(name); continue; }
            for (int i = 0; i < count; i++, put++) inv.enemyInventory.Add(kind.GetComponent<ItemInfo>()); // the game makes its own copy
        }
        Plugin.L.LogInfo($"'{t.Text("name")}' at {t.Where} carries {put} more items.");
        Unknown(unknown);
    }

    // ------------------------------------------------------------------ while the map runs

    /// <summary>The use key on something. If it's one of ours, the game has opened it by now. False: it isn't.</summary>
    public static bool Used(Interaction used)
    {
        if (!Uses.TryGetValue(used.Pointer, out var b)) return false;
        First(b);
        return true;
    }

    private static void First(Box b)
    {
        if (b.Opened) return;
        b.Opened = true;
        Plugin.L.LogInfo($"She {(b.Shop ? "looks at what is for sale in" : "searches")} '{Title(b)}' for the first time, {b.Is.objectsContained.Count} items.");
        if (!b.Trader) Parts.SetOff(b.Thing.Text("target")); // a trader's is the way it walks
    }

    private static string Title(Box b) => b.Is.GetComponent<frob>().Fullname;

    /// <summary>She has asked somebody for what they sell: that opens once the talk is over.</summary>
    public static void Buy(Thing from, UIConversationPanel talk)
    {
        _open = from is null ? null : All.Find(b => b.Trader && b.Thing == from);
        _talk = talk;
        _waited = 0;
        if (_open is null) Plugin.L.LogWarning($"{_map}: an answer leads to '{TalkPlan.Shop}', but '{from?.Text("name") ?? "nobody"}' has nothing in \"sells\".");
    }

    public static void Tick()
    {
        // The end of a talk switches the inventory off, so the shop comes a moment after it.
        if (_open is not null && !(Util.Alive(_talk) && _talk.conversationBegan) && ++_waited > 2)
        {
            var b = _open;
            _open = null;
            _talk = null;
            Util.Try("Opening a shop", () => Open(b));
        }
        if (Time.unscaledTime < _look) return;
        _look = Time.unscaledTime + 0.25f;
        foreach (var b in All)
        {
            if (!b.There || b.Trader) continue;
            if (Util.Alive(b.Seen)) b.At = b.Seen.transform.position;
            else Util.Try("A broken container", () => Spill(b));
        }
    }

    /// <summary>What she has in her pocket at the start of the map. If she comes from another one, she has her own.</summary>
    public static void Money(Level level)
    {
        var inv = GameObjects.Instance.inventory3D;
        float money = level.World.Num("money", -1f);
        if (money < 0f || !Util.Alive(inv)) return;
        inv.Money = Mathf.RoundToInt(Math.Min(money, 1000000f));
        Plugin.L.LogInfo($"She starts with {inv.Money} money.");
    }

    private static void Open(Box b)
    {
        // It may have died or turned on her in the meantime.
        if (!Util.Alive(b.Seen) || Things.Dead(b.Seen) || b.Seen.GetComponentInChildren<EnemyController>(true) is { squadHatesPlayer: true }) return;
        GameObjects.Instance.inventory3D.turnOnInventory();
        b.Is.BeginLoot();
        First(b);
    }

    /// <summary>A crate that is shot to pieces: what was in it lies there now.</summary>
    private static void Spill(Box b)
    {
        b.There = false;
        var loot = GameObjects.Instance.lootUI;
        if (Util.Alive(loot) && loot.lootOn && loot.currentContainer is { } open && open.Pointer == b.Is.Pointer) loot.closeContainer();
        var items = Inside(b);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            item.clearContainer(); // takes it out of the list, too
            item.transform.position = b.At + new Vector3(i % 3 * 0.15f - 0.15f, 0.25f + i * 0.08f, i / 3 % 3 * 0.15f - 0.15f);
            var body = item.GetComponent<Rigidbody>();
            if (Util.Alive(body)) body.isKinematic = false;
        }
        Plugin.L.LogInfo($"'{Title(b)}' is broken, {items.Count} items fall out.");
    }

    private static List<ItemInfo> Inside(Box b)
    {
        var items = new List<ItemInfo>();
        foreach (var i in b.Is.objectsContained)
            if (Util.Alive(i)) items.Add(i);
        return items;
    }

    // ------------------------------------------------------------------ saving

    /// <summary>What is in every container right now, by the numbers the game saves the items under.</summary>
    public static void Keep(Kept save)
    {
        foreach (var b in All)
            if (b.Filled)
                save.Boxes[b.Name] = (b.Opened, Inside(b).Select(i => i.GetComponent<SaveSystemComponent>()).Where(s => Util.Alive(s)).Select(s => s.instanceID).ToList());
    }

    /// <summary>The game has made the items and the furniture again: everything back to where it was.</summary>
    /// <param name="there">What the game has made, by its number in the save.</param>
    public static void Restore(IReadOnlyDictionary<int, GameObject> there)
    {
        foreach (var (t, go) in Things.Placed) Util.Try("A container from the save", () => Come(t, go));
        if (Saves.Kept is not { } save) return;
        int own = 0, back = 0, missing = 0;
        foreach (var b in All)
        {
            if (!save.Boxes.TryGetValue(b.Name, out var was)) continue;
            b.Filled = true;
            b.Opened = was.Opened;
            foreach (int id in was.Items)
            {
                var item = there.TryGetValue(id, out var go) && Util.Alive(go) ? go.GetComponent<ItemInfo>() : null;
                if (!Util.Alive(item)) { missing++; continue; }
                if (b.Is.objectsContained.Contains(item)) own++;
                else back++;
                Util.Try("Putting an item back into a container", () => PutIn(b, item));
            }
        }
        if (save.Boxes.Count > 0) Plugin.L.LogInfo($"Containers from the save: {save.Boxes.Count}; items in them: {own} by the game, {back} put back, {missing} missing.");
    }
}
