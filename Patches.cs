using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace MapImporter;

/// <summary>
/// Where the mod hooks into the game: a level has loaded (build the map), the main menu (the button), and saving and
/// loading, which must leave the player's saves alone. Custom maps can't be saved in: a save of one would be a save of
/// the arena, with her stuck in its walls.
/// </summary>
internal static class Patches
{
    private static bool _chosen; // a save picked in the load menu, not the quickload key

    public static void Apply()
    {
        var h = new Harmony(Plugin.Guid);
        bool level = Patch(h, AccessTools.Method(typeof(SceneManager), nameof(SceneManager.Internal_SceneLoaded)), null, nameof(LevelLoaded));
        bool menu = Patch(h, AccessTools.Method(typeof(MainMenu), nameof(MainMenu.Update)), null, nameof(MenuTick));
        bool save = Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.SaveProcedure)), nameof(Save), null)
                    & Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.AutosaveOnLevelStart)), nameof(Save), null);
        bool load = Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.LoadProcedure)), nameof(Load), null)
                    & Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.Update)), nameof(Keys), null)
                    & Patch(h, AccessTools.Method(typeof(SaveSelectionMenu), nameof(SaveSelectionMenu.saveButtonPressed)), nameof(Choosing), nameof(Chosen))
                    & Patch(h, AccessTools.Method(typeof(SaveSelectionMenu), nameof(SaveSelectionMenu.confirmLoadButtonPressed)), nameof(Choosing), nameof(Chosen));
        bool death = Patch(h, AccessTools.Method(typeof(DEAD), nameof(DEAD.Update)), nameof(Dead), null);
        Plugin.L.LogInfo($"Hooks: level={level} menu={menu} no saving={save} loading={load} death={death}");
    }

    private static bool Patch(Harmony h, MethodBase method, string prefix, string postfix)
    {
        if (method is null) return false;
        try
        {
            h.Patch(method, prefix is null ? null : new HarmonyMethod(typeof(Patches), prefix), postfix is null ? null : new HarmonyMethod(typeof(Patches), postfix));
            return true;
        }
        catch (Exception e)
        {
            Plugin.L.LogWarning($"Couldn't hook {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
            return false;
        }
    }

    private static void LevelLoaded(Scene scene, LoadSceneMode mode)
    {
        try { Session.Loaded(scene, mode); }
        catch (Exception e) { Plugin.L.LogError($"Loading the map failed: {e}"); }
    }

    private static void MenuTick(MainMenu __instance)
    {
        try { Menu.Tick(__instance); }
        catch (Exception e) { Util.Warn("menu", e); }
    }

    private static bool Save()
    {
        if (Session.Playing is null) return true;
        Plugin.L.LogInfo("Not saved: custom maps can't be saved in.");
        return false;
    }

    /// <summary>
    /// The quickload key starts the map again. Where saving is blocked the game doesn't get as far as loading: it answers
    /// this key with "Saving disabled" too, so it's looked at before the game does.
    /// </summary>
    private static bool Keys(SaveHandler __instance)
    {
        if (Session.Playing is null) return true;
        try
        {
            if (!Util.Alive(__instance.loadBind) || !__instance.loadBind.justNowDown()) return true;
            Session.Restart();
            return false;
        }
        catch (Exception e)
        {
            Util.Warn("quickload", e);
            return true;
        }
    }

    private static void Choosing() => _chosen = true;
    private static void Chosen() => _chosen = false;

    /// <summary>
    /// Loading in a custom map: a save picked in the menu is loaded with its level loaded afresh, even if that's the
    /// arena (the game would load it into the custom map). Anything else that wants to load starts the map again.
    /// </summary>
    private static bool Load(string saveName)
    {
        if (Session.Playing is null) return true;
        try
        {
            if (_chosen) SaveVersionController.goToSceneLastSavedIn(saveName, true);
            else Session.Restart();
        }
        catch (Exception e) { Plugin.L.LogError($"Loading failed: {e}"); }
        return false;
    }

    /// <summary>After her death the reload key starts the map again, not the last save.</summary>
    private static bool Dead(DEAD __instance)
    {
        if (Session.Playing is null) return true;
        try
        {
            bool again = Util.Alive(__instance.reloadKeybind) && __instance.reloadKeybind.justNowDown()
                         || Util.Alive(__instance.quickLoadKeybind) && __instance.quickLoadKeybind.justNowDown();
            if (!again) return true;
            __instance.enabled = false;
            Session.Restart();
            return false;
        }
        catch (Exception e)
        {
            Util.Warn("death", e);
            return true;
        }
    }
}
