using System;
using UnityEngine.SceneManagement;

namespace MapImporter;

/// <summary>Which map is about to be played, and which one is being played.</summary>
internal static class Session
{
    /// <summary>The level a map is put into: the smallest with every NPC and item of the game loaded.</summary>
    public const string Host = "arena";

    /// <summary>The next time the arena loads, it becomes this map.</summary>
    public static MapEntry Next { get; private set; }

    /// <summary>The save of that map that is loaded with it (null: it starts from the beginning).</summary>
    private static string _save;

    /// <summary>The map being played (null: a level of the game's own).</summary>
    public static MapEntry Playing { get; private set; }

    /// <summary>One of the story's saves is about to load: the map being played is over.</summary>
    private static bool _leaving;

    /// <summary>The game itself may go to the level of a save right now.</summary>
    public static bool Through { get; private set; }

    /// <summary>Another level or map is on its way already.</summary>
    public static bool Under => Next is not null || _leaving;

    public static void Loaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return; // the inventory and the like, loaded on top
        bool left = Playing is not null;
        Playing = null;
        _leaving = false;
        Saves.Back();
        Saves.Forget();
        Util.Try("Clearing the last map away", () =>
        {
            BigMap.Stop();
            Nav.Clear();
            Parts.Clear();
            Lights.Clear();
            Things.Clear();
            Squads.Clear();
            Weapons.Clear();
            Surfaces.Clear();
            Marks.Clear();
            Talks.Clear();
            Actions.Clear();
            Sounds.Clear();
            Music.Clear();
            Journal.Clear();
            Notes.Clear();
            Papers.Clear();
            Boxes.Clear();
            Hacks.Clear();
            Panes.Clear();
            KeyLook.Clear();
            Made.Clear();
        });
        var next = Next;
        if (next is null)
        {
            if (left || Carry.On) Util.Try("Leaving her things behind", Carry.Drop); // nothing from a custom map gets into the game's own levels
            return;
        }
        if (scene.name != Host)
        {
            // Something on the way there. Back in the main menu it's another matter: the map was given up.
            if (!Util.Alive(UnityEngine.Object.FindObjectOfType<MainMenu>())) return;
            Next = null;
            if (left || Carry.On) Util.Try("Leaving her things behind", Carry.Drop);
            return;
        }
        Next = null;
        if (_save is not null && Carry.On) Util.Try("Leaving her things behind", Carry.Drop); // she has what is in the save
        Playing = next; // already now: nothing may be saved while it's built
        Saves.Look(next, _save);
        if (!World.Build(scene, next))
        {
            Playing = null;
            if (Carry.On) Util.Try("Leaving her things behind", Carry.Drop);
            return;
        }
        Util.Try("Switching off saving until the map runs", () =>
        {
            foreach (var s in UnityEngine.Object.FindObjectsOfType<SaveHandler>()) s.blockSavesOnThisScene = true;
        });
        Saves.Take(next);
    }

    /// <summary>
    /// The quickload key, or the reload key after her death: back to the save made or loaded since the map was started,
    /// as in the game's own levels. Without one the map starts again.
    /// </summary>
    public static void Again()
    {
        if (Playing is null || Under) return;
        if (Saves.Any) SaveVersionController.goToSceneLastSavedIn(SaveVersionController.currentSaveName, true);
        else Restart();
    }

    /// <summary>
    /// The game is about to load a save made in this map (it loads the save's level, the arena): the map comes along.
    /// The level always loads afresh, so nothing that happened since the save is left over. False: there's no such save.
    /// </summary>
    public static bool Resume(string save)
    {
        if (Under) return false;
        if (!Saves.Exists(save))
        {
            Plugin.L.LogWarning($"There is no save '{save}' of the map '{Playing.Name}'.");
            return false;
        }
        Plugin.L.LogInfo($"Loading '{save}' of the map '{Playing.Name}'.");
        Next = Playing;
        _save = save;
        return true;
    }

    /// <summary>From the main menu: the arena is about to load, and becomes this map from its beginning.</summary>
    public static void Start(MapEntry map)
    {
        Next = map;
        _save = null;
    }

    /// <summary>
    /// A save that lies somewhere else than the game looks right now, picked in the list. A map's: the arena loads, and
    /// becomes that map with that save. The story's, from inside a map: the game does it, once its own folder is back.
    /// </summary>
    public static void FromMenu(string shown)
    {
        if (Under) return;
        var (map, save, _) = Saves.Shown(shown);
        if (map is null)
        {
            Plugin.L.LogInfo($"Out of the map '{Playing.Name}', to the story's save '{save}'.");
            _leaving = true; // nothing is saved or loaded in the map any more
            Saves.Back();
            Through = true;
            try { SaveVersionController.goToSceneLastSavedIn(save, true); }
            finally { Through = false; }
            return;
        }
        try { Maps.Check(map); }
        catch (Exception e)
        {
            Plugin.L.LogError($"'{shown}' can't be loaded, the map can't be read: {e.Message}.");
            Saves.Say("Map broken, see log");
            SaveVersionController.loadingSceneAnew = false; // the click had set it
            return;
        }
        Plugin.L.LogInfo($"Loading '{save}' of the map '{map.Name}' from {(Playing is null ? "the main menu" : $"the map '{Playing.Name}'")}.");
        Next = map;
        _save = save;
        SaveVersionController.currentSaveName = ""; // none of the game's own saves, as when the game has just started
        var screen = UnityEngine.Object.FindObjectOfType<LoadingScreen>();
        if (Util.Alive(screen)) screen.loadLevel(Host, true); // as the game does with a save of its own
        else SceneManager.LoadScene(Host);
    }

    /// <summary>She has left the map: to the main menu, the way the game goes there from its own ending.</summary>
    public static void Leave()
    {
        if (Playing is null || Under) return;
        Plugin.L.LogInfo($"The map '{Playing.Name}' is over, back to the main menu.");
        _leaving = true; // nothing is saved or loaded in the map any more
        var screen = UnityEngine.Object.FindObjectOfType<LoadingScreen>();
        if (Util.Alive(screen)) screen.loadLevel("main menu", false);
        else SceneManager.LoadScene("main menu");
    }

    /// <summary>Plays the same map again from the start (the file is read again too).</summary>
    public static void Restart()
    {
        if (Playing is null || Under) return;
        Plugin.L.LogInfo($"Starting '{Playing.Name}' again.");
        Load(Playing);
    }

    /// <summary>From the map being played on to another one, which starts from its beginning. She keeps what she has on her.</summary>
    public static void Go(MapEntry map)
    {
        if (Playing is null || Under) return;
        try { Maps.Check(map); }
        catch (Exception e)
        {
            Plugin.L.LogError($"The map '{map.Name}' can't be read: {e.Message}.");
            Saves.Say("Map broken, see log");
            return;
        }
        Plugin.L.LogInfo($"On to the map '{map.Name}'.");
        Next = map; // from now on nothing is saved here: her things are about to go
        Util.Try("Packing her things", Carry.Pack);
        Load(map);
    }

    private static void Load(MapEntry map)
    {
        Start(map);
        SaveVersionController.RestartSceneNoSave(SceneManager.GetActiveScene());
    }
}
