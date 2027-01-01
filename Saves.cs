using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// Saving in a custom map. The game does it, but into a folder of the map's own: while a custom map is played, the game
/// is told that its saves lie there, and as soon as the map is left, that they lie where they always did. So the
/// player's own saves are never written, overwritten, deleted or even listed from inside a custom map.
/// </summary>
internal static class Saves
{
    private const string File = "map.txt"; // our own file next to the game's

    /// <summary>What the game knew before the map: goes back in when it's left.</summary>
    private sealed record Real(string Dir, string Dir2, string Name, string Scene, bool Position, bool Loaded);

    private static Real _real;
    private static string _own;
    private static bool _saving;
    private static DateTime _since;
    private static readonly HashSet<IntPtr> Told = new();

    /// <summary>The save the map being played starts with, until that is done (null: it started from the beginning).</summary>
    public static string Resume;

    /// <summary>What the mod remembered in that save.</summary>
    public static Kept Kept { get; private set; }

    /// <summary>The game has loaded the save; and whether there was anything to load.</summary>
    public static bool Done { get; private set; }
    public static bool Worked { get; private set; }

    /// <summary>The map runs, so it can be saved.</summary>
    public static bool Open { get; private set; }

    public static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "MapImporter", "Saves");
    private static string Of(MapEntry map) => Kept.Folder(Folder, Maps.Folder, map.Path);

    /// <summary>The game's saves are the map's own right now, everywhere it looks them up.</summary>
    public static bool Ours => _own is not null && SaveVersionController.SAVEDIR == _own && FilePathDefs.SAVEDIR == _own;

    // ------------------------------------------------------------------ the folder

    /// <summary>Before the map is built: what was remembered in the save it comes with.</summary>
    public static void Look(MapEntry map, string save)
    {
        Resume = save;
        Kept = null;
        Done = Worked = Open = false;
        if (Resume is null) return;
        try
        {
            string file = Of(map) + Resume + "/" + File;
            if (System.IO.File.Exists(file)) Kept = Kept.Read(System.IO.File.ReadAllText(file));
        }
        catch (Exception e) { Util.Warn("reading the save", e); }
        if (Kept is null) Plugin.L.LogWarning($"The save '{Resume}' has no {File}: doors and triggers are as at the start.");
    }

    /// <summary>The map is built, nothing in the level has started yet: from now on the game's saves are this map's.</summary>
    public static bool Take(MapEntry map)
    {
        Back();
        try
        {
            string own = Of(map);
            Directory.CreateDirectory(own);
            _real = new Real(SaveVersionController.SAVEDIR, FilePathDefs.SAVEDIR, SaveVersionController.currentSaveName, SaveVersionController.sceneLastSavedIn,
                SaveVersionController.useSavedPlayerPosition, SaveVersionController.fileExistsAndWasLoaded);
            _own = own;
            SaveVersionController.SAVEDIR = own;
            FilePathDefs.SAVEDIR = own;
            if (!Ours) throw new InvalidOperationException("the game doesn't take another folder");
            if (Resume is null)
            {
                SaveVersionController.logOutOfCurrentSave(); // as the game does for a new game: the first free name
                SaveVersionController.loadingSceneAnew = false;
            }
            else
            {
                SaveVersionController.currentSaveName = Resume;
                SaveVersionController.sceneLastSavedIn = Session.Host;
                SaveVersionController.useSavedPlayerPosition = true;
                SaveVersionController.loadingSceneAnew = true;
            }
            Plugin.L.LogInfo($"Saves of this map: {own} (now '{SaveVersionController.currentSaveName}'{(Resume is null ? "" : ", loading")}).");
            return true;
        }
        catch (Exception e)
        {
            Plugin.L.LogError($"This map can't be saved in: {e}");
            Back();
            Resume = null;
            return false;
        }
    }

    /// <summary>The map is left: the game's saves are the player's own again.</summary>
    public static void Back()
    {
        Open = false;
        _saving = false;
        Told.Clear();
        if (_real is null) { _own = null; return; }
        var r = _real;
        SaveVersionController.SAVEDIR = r.Dir;
        FilePathDefs.SAVEDIR = r.Dir2;
        SaveVersionController.currentSaveName = r.Name;
        SaveVersionController.sceneLastSavedIn = r.Scene;
        SaveVersionController.useSavedPlayerPosition = r.Position;
        SaveVersionController.fileExistsAndWasLoaded = r.Loaded;
        _real = null;
        _own = null;
        bool right = SaveVersionController.SAVEDIR == r.Dir && FilePathDefs.SAVEDIR == r.Dir2;
        if (right) Plugin.L.LogInfo("The game's own saves are back in place.");
        else Plugin.L.LogError("The game's own save folder couldn't be put back! Please restart the game before you save or load.");
    }

    // ------------------------------------------------------------------ the list to load from

    // What the list shows of saves that lie somewhere else than the game looks right now: in the main menu those of the
    // maps, in a map those of the other maps and the story's (they have no map). Their names have a colon, which no save
    // where the game looks can have (they are names of folders), so the two can't be taken for each other.
    private static readonly Dictionary<string, (MapEntry Map, string Save, string Dir)> InMenu = new();

    public static bool Shows(string name) => name is not null && InMenu.ContainsKey(name);
    public static (MapEntry Map, string Save, string Dir) Shown(string name) => InMenu[name];
    public static void Forget() => InMenu.Clear();

    /// <summary>
    /// The saves of all maps that are still there, the newest first, as "map: save"; in a map those of the other ones, and
    /// after them the story's.
    /// </summary>
    public static List<string> List()
    {
        Forget();
        var maps = Directory.Exists(Folder) ? Maps.Find() : new();
        foreach (var map in maps)
        {
            string dir = Of(map);
            if (!Directory.Exists(dir) || dir == _own) continue;
            // Two maps of the same name: their files tell them apart.
            string title = maps.Count(m => m.Name.Equals(map.Name, StringComparison.OrdinalIgnoreCase)) > 1 ? Path.GetFileName(dir.TrimEnd('/')) : map.Name;
            foreach (var d in Directory.GetDirectories(dir))
                if (System.IO.File.Exists(d + "/metadata")) InMenu[$"{title}: {Path.GetFileName(d)}"] = (map, Path.GetFileName(d), d);
        }
        var list = Newest();
        if (!Ours || !Directory.Exists(_real.Dir)) return list;
        var others = InMenu.ToList();
        InMenu.Clear();
        foreach (var d in Directory.GetDirectories(_real.Dir))
            if (System.IO.File.Exists(d + "/metadata")) InMenu[$"Story: {Path.GetFileName(d)}"] = (null, Path.GetFileName(d), d);
        list.AddRange(Newest().Where(s => !list.Contains(s)));
        foreach (var o in others) InMenu[o.Key] = o.Value;
        return list;
    }

    private static List<string> Newest() => InMenu.OrderByDescending(s => System.IO.File.GetLastWriteTimeUtc(s.Value.Dir + "/metadata")).Select(s => s.Key).ToList();

    /// <summary>Deletes a map's save. The game has asked the player before. The story's saves stay: a map doesn't touch them.</summary>
    public static void Delete(string shown)
    {
        var (map, _, dir) = Shown(shown);
        if (map is null)
        {
            Plugin.L.LogInfo($"'{shown}' stays: the story's saves can only be deleted in the main menu.");
            Say("Delete it in the main menu");
            return;
        }
        if (Path.GetFullPath(dir).StartsWith(Path.GetFullPath(Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(dir)) Directory.Delete(dir, true);
        InMenu.Remove(shown);
        Plugin.L.LogInfo($"Deleted the save '{shown}'.");
    }

    /// <summary>A line of text where the game says that it has saved.</summary>
    public static void Say(string text)
    {
        Handler()?.SetSaveMessage(text, Color.white, 2f); // three seconds, and three more to fade
    }

    // ------------------------------------------------------------------ the game saves and loads

    /// <summary>The map has started: the arena, which can't be saved in, now can.</summary>
    public static void Allow()
    {
        if (!Ours) return;
        var sh = Handler();
        if (sh is null) return;
        Open = true;
        sh.blockSavesOnThisScene = false;
        sh.useSaveRooms = false;
        // The arena has said that saving is off.
        if (Util.Alive(sh.savemessage) && sh.savemessage.text == "Saving disabled") sh.SetSaveMessage("", Color.white, 0f);
    }

    /// <summary>
    /// She has come from another map with her things: the game saves at the start of its levels, and so does this, or
    /// they'd be gone when the map starts again after a death. Unless the player has switched that off in the options.
    /// </summary>
    public static void Auto()
    {
        if (!Ours || Handler() is not { } sh) return;
        if (PlayerPrefs.GetInt("SetAutoSave", 0) != 0) Plugin.L.LogInfo("No save at the start: autosave is off in the options.");
        else sh.SaveProcedure(false, "Autosave");
    }

    private static SaveHandler Handler()
    {
        var all = GameObjects.Instance;
        var sh = Util.Alive(all) ? all.saveHandler : null;
        if (!Util.Alive(sh)) sh = Object.FindObjectOfType<SaveHandler>();
        return Util.Alive(sh) ? sh : null;
    }

    /// <summary>The game wants to save. Outside of custom maps never into a map's folder, inside never anywhere else.</summary>
    public static bool Before(string name)
    {
        _saving = false;
        if (Shows(name)) return false; // from elsewhere: never saved over
        if (Session.Playing is null)
        {
            if (_real is not null) Back();
            return true;
        }
        if (!Open || !Ours || Session.Under || Ending.On)
        {
            Plugin.L.LogInfo("Not saved: the map isn't ready for it.");
            return false;
        }
        _saving = true;
        _since = DateTime.UtcNow.AddSeconds(-2);
        return true;
    }

    /// <summary>The game has saved: what it doesn't know goes next to it.</summary>
    public static void After()
    {
        if (!_saving) return;
        _saving = false;
        if (Session.Playing is null || !Ours) return;
        string name = SaveVersionController.currentSaveName;
        string dir = _own + name + "/";
        // It may have put it off for a moment, or failed.
        if (!System.IO.File.Exists(dir + "metadata") || System.IO.File.GetLastWriteTimeUtc(dir + "metadata") < _since) return;
        var k = new Kept();
        var pm = GameObjects.Instance.playerMovement;
        if (Util.Alive(pm)) { var at = pm.transform.position; k.At = new[] { at.x, at.y, at.z }; }
        Parts.Keep(k);
        Lights.Keep(k);
        Things.Keep(k, Parts.Level);
        Talks.Keep(k);
        Music.Keep(k);
        Journal.Keep(k);
        Notes.Keep(k);
        Boxes.Keep(k);
        Hacks.Keep(k);
        Panes.Keep(k);
        System.IO.File.WriteAllText(dir + File, k.Write());
        int Of(Fate f) => k.Things.Values.Count(t => t.Fate == f);
        Plugin.L.LogInfo($"Saved '{name}' of the map '{Session.Playing.Name}': {k.Parts.Count} doors, buttons and triggers, {Of(Fate.Saved)} NPCs, items and furniture ({Of(Fate.Gone)} gone, {Of(Fate.Again)} the game can't save).");
    }

    /// <summary>Is there a save made or loaded since the map was started?</summary>
    public static bool Any => Ours && Exists(SaveVersionController.currentSaveName);

    public static bool Exists(string name) => Ours && !string.IsNullOrEmpty(name) && System.IO.File.Exists(_own + name + "/metadata");

    /// <summary>The level has started and the game has loaded the save into it.</summary>
    public static void Loaded()
    {
        if (Resume is null || Done) return;
        Done = true;
        Worked = SaveVersionController.fileExistsAndWasLoaded;
    }

    /// <summary>
    /// The arena's list of what can be made again from a save lacks some of the NPCs and items a map can have (it has a
    /// shorter one than the other levels). All that are loaded have their number, so they are added.
    /// </summary>
    public static void Know(AbstractSaveHandler h)
    {
        if (Session.Playing is null || !Util.Alive(h) || h.prefabLookup is not { } known || !Told.Add(h.Pointer)) return;
        var added = new List<string>();
        void Add(GameObject go)
        {
            if (go.scene.IsValid()) return;
            var s = go.GetComponent<SaveSystemComponent>();
            if (!Util.Alive(s) || s.prefabID <= 0 || known.ContainsKey(s.prefabID)) return;
            known.Add(s.prefabID, go);
            added.Add(go.name.Trim());
        }
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ItemInfo>()))
            if (o?.TryCast<ItemInfo>() is { } ii && Util.Alive(ii) && ii.transform.parent == null) Add(ii.gameObject);
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<EnemyController>()))
            if (o?.TryCast<EnemyController>() is { } ec && Util.Alive(ec)) Add(ec.transform.root.gameObject);
        foreach (var go in Furniture.Saved()) Add(go);
        if (added.Count > 0) Plugin.L.LogInfo($"Can be loaded too: {string.Join(", ", added)}.");
    }
}
