using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace MapImporter;

/// <summary>
/// Where the mod hooks into the game: a level has loaded (build the map), the main menu (the button), and saving and
/// loading, which must leave the player's own saves alone and bring the map along (see <see cref="Saves"/>).
/// </summary>
internal static class Patches
{
    public static void Apply()
    {
        var h = new Harmony(Plugin.Guid);
        bool level = Patch(h, AccessTools.Method(typeof(SceneManager), nameof(SceneManager.Internal_SceneLoaded)), null, nameof(LevelLoaded));
        bool menu = Patch(h, AccessTools.Method(typeof(MainMenu), nameof(MainMenu.Update)), nameof(NotOver), nameof(MenuTick))
                    & Patch(h, AccessTools.Method(typeof(MainMenu), nameof(MainMenu.OpenMenu)), nameof(NotOver), null);
        bool save = Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.SaveProcedure)), nameof(Save), nameof(Saved))
                    & Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.AutosaveOnLevelStart)), nameof(Autosave), null)
                    & Patch(h, AccessTools.Method(typeof(SaveVersionController), nameof(SaveVersionController.eraseFile)), nameof(Erase), null);
        bool load = Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.LoadProcedure)), nameof(Load), nameof(Loaded))
                    & Patch(h, AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.Update)), nameof(Keys), null)
                    & Patch(h, AccessTools.Method(typeof(SaveVersionController), nameof(SaveVersionController.goToSceneLastSavedIn), new[] { typeof(string), typeof(bool) }), nameof(Going), null)
                    & Patch(h, AccessTools.Method(typeof(AbstractSaveHandler), nameof(AbstractSaveHandler.GeneratePrefabLookup)), null, nameof(Known));
        bool list = Patch(h, AccessTools.Method(typeof(SaveVersionController), nameof(SaveVersionController.getAllSaveNames)), null, nameof(Listing))
                    & Patch(h, AccessTools.Method(typeof(SaveSelectionMenu), nameof(SaveSelectionMenu.displayAllFiles)), nameof(List), nameof(Listed))
                    & Patch(h, AccessTools.Method(typeof(SaveSelectionMenu), nameof(SaveSelectionMenu.saveButtonPressed)), nameof(Picked), null);
        bool walk = Patch(h, AccessTools.Method(typeof(PlayerMovement), nameof(PlayerMovement.Update)), nameof(BeforeStep), nameof(AfterStep));
        bool use = Patch(h, AccessTools.Method(typeof(Interaction), nameof(Interaction.Interact)), nameof(Using), nameof(Used))
                   & Patch(h, AccessTools.Method(typeof(Interaction), nameof(Interaction.Display)), nameof(BeforeName), nameof(AfterName));
        bool talks = Patch(h, AccessTools.Method(typeof(NPCConversation), nameof(NPCConversation.StartConversation)), nameof(BeforeTalk), nameof(TalkBegun))
                     & Patch(h, AccessTools.Method(typeof(UIConversationPanel), nameof(UIConversationPanel.Reply)), nameof(BeforeAnswer), nameof(Answered));
        bool diary = Patch(h, AccessTools.Method(typeof(QuestLog), nameof(QuestLog.addConversationLog)), nameof(BeforeLog), null)
                     & Patch(h, AccessTools.Method(typeof(QuestLog), nameof(QuestLog.clickDialogItem)), nameof(DiaryOpens), nameof(DiaryOpened));
        bool peace = Patch(h, AccessTools.Method(typeof(Senses), nameof(Senses.seeTarget)), nameof(MayFight), null);
        bool surfaces = Patch(h, AccessTools.Method(typeof(FootstepController), nameof(FootstepController.onStart)), null, nameof(SurfacesReady));
        bool marks = Patch(h, AccessTools.Method(typeof(EffectPoolManager), nameof(EffectPoolManager.next)), null, nameof(EffectPlaced));
        bool death = Patch(h, AccessTools.Method(typeof(DEAD), nameof(DEAD.Update)), nameof(Dead), null);
        Plugin.L.LogInfo($"Hooks: level={level} menu={menu} saving={save} loading={load} save list={list} death={death} movement={walk} use={use} surfaces={surfaces} marks={marks} talks={talks} diary={diary} peace={peace}");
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

    private static void SurfacesReady(FootstepController __instance)
    {
        try { Surfaces.Ready(__instance); }
        catch (Exception e) { Util.Warn("surfaces", e); }
    }

    private static void EffectPlaced(EffectPoolManager __instance)
    {
        if (Session.Playing is null) return;
        try { Marks.Placed(__instance); }
        catch (Exception e) { Util.Warn("marks", e); }
    }

    /// <summary>Over the ending of a map there is no menu.</summary>
    private static bool NotOver() => !Ending.On;

    private static void MenuTick(MainMenu __instance)
    {
        try { Menu.Tick(__instance); }
        catch (Exception e) { Util.Warn("menu", e); }
    }

    /// <summary>Climbing and swimming, around the game's own movement. Without ladders or water in the map there's nothing to do.</summary>
    private static void BeforeStep(PlayerMovement __instance)
    {
        if (Session.Playing is null || !Parts.Any) return;
        try { Walk.Before(__instance); }
        catch (Exception e) { Util.Warn("movement", e); }
    }

    private static void AfterStep(PlayerMovement __instance)
    {
        if (Session.Playing is null || !Parts.Any) return;
        try { Walk.After(__instance); }
        catch (Exception e) { Util.Warn("movement", e); }
    }

    /// <summary>Before the use key does what the game has for it. Over the ending of a map it only goes on.</summary>
    private static bool Using(Interaction __instance)
    {
        if (Ending.On) return false;
        if (Session.Playing is null || !Parts.Any) return true;
        try { Parts.Using(__instance); }
        catch (Exception e) { Util.Warn("key", e); }
        return true;
    }

    /// <summary>The line the game shows for what she looks at. A door she has the key for isn't locked in it.</summary>
    private static void BeforeName(Interaction __instance, out doorScript __state)
    {
        __state = null;
        if (Session.Playing is null || !Parts.Any) return;
        try
        {
            __state = Parts.Opens(__instance);
            if (__state is not null) __state.locked = false;
        }
        catch (Exception e) { Util.Warn("door", e); }
    }

    private static void AfterName(doorScript __state)
    {
        if (__state is not null) __state.locked = true;
    }

    private static void Used(Interaction __instance)
    {
        if (Session.Playing is null || Ending.On) return;
        try { if (!Notes.Used(__instance) && !Boxes.Used(__instance) && Parts.Any) Parts.Used(__instance); }
        catch (Exception e) { Util.Warn("use", e); }
    }

    private static bool MayFight(Senses __instance, UnityEngine.Transform __1)
    {
        try { return Talks.MayFight(__instance, __1); }
        catch (Exception e) { Util.Warn("peace", e); }
        return true;
    }

    private static void BeforeTalk(NPCConversation __instance)
    {
        if (!Talks.Any) return;
        try { Talks.Before(__instance); }
        catch (Exception e) { Util.Warn("talk", e); }
    }

    private static void TalkBegun(NPCConversation __instance)
    {
        if (!Talks.Any) return;
        try { Talks.Begun(__instance); }
        catch (Exception e) { Util.Warn("talk", e); }
    }

    /// <summary>Which answer it is has to be seen before the game goes on to the next line.</summary>
    private static void BeforeAnswer(UIConversationPanel __instance, int __0, out TalkAnswer __state)
    {
        __state = null;
        if (!Talks.Any) return;
        try { __state = Talks.Chosen(__instance, __0); }
        catch (Exception e) { Util.Warn("answer", e); }
    }

    private static void Answered(UIConversationPanel __instance, TalkAnswer __state)
    {
        if (__state is null) return;
        try { Talks.Answered(__instance, __state); }
        catch (Exception e) { Util.Warn("answer", e); }
    }

    private static void BeforeLog(ref UnityEngine.Vector2Int __1)
    {
        if (!Talks.Any) return;
        try { __1.m_Y = Talks.Logged(__1.m_Y); }
        catch (Exception e) { Util.Warn("diary", e); }
    }

    private static void DiaryOpens() => Diary(true);

    private static void DiaryOpened() => Diary(false);

    private static void Diary(bool open)
    {
        if (!Talks.Any) return;
        try { Talks.Diary(open); }
        catch (Exception e) { Util.Warn("diary", e); }
    }

    private static bool Save(string __1)
    {
        try { return Saves.Before(__1); }
        catch (Exception e)
        {
            Plugin.L.LogError($"Not saved: {e}");
            return false;
        }
    }

    private static void Saved()
    {
        try { Saves.After(); }
        catch (Exception e) { Plugin.L.LogError($"The map's doors and triggers couldn't be saved: {e}"); }
    }

    /// <summary>The game saves at the start of a level by itself: not in a custom map.</summary>
    private static bool Autosave() => Session.Playing is null;

    /// <summary>The game deletes a save (or empties it, to write it anew): in a custom map only one of that map's.</summary>
    private static bool Erase(string saveName)
    {
        if (Saves.Shows(saveName))
        {
            try { Saves.Delete(saveName); }
            catch (Exception e) { Plugin.L.LogError($"'{saveName}' couldn't be deleted: {e.Message}"); }
            return false;
        }
        if (Session.Playing is null || Saves.Ours) return true;
        Plugin.L.LogWarning("Not deleted: only the saves of this map can be deleted here.");
        return false;
    }

    private static void Known(AbstractSaveHandler __instance)
    {
        try { Saves.Know(__instance); }
        catch (Exception e) { Util.Warn("prefab list", e); }
    }

    /// <summary>
    /// The quickload key. Where saving is blocked the game doesn't get as far as loading: it answers this key with
    /// "Saving disabled" too, so it's looked at before the game does.
    /// </summary>
    private static bool Keys(SaveHandler __instance)
    {
        if (Session.Playing is null) return true;
        if (Ending.On) return false;
        try
        {
            if (!Util.Alive(__instance.loadBind) || !__instance.loadBind.justNowDown()) return true;
            Session.Again();
            return false;
        }
        catch (Exception e)
        {
            Util.Warn("quickload", e);
            return true;
        }
    }

    /// <summary>The list comes up, to save or to load.</summary>
    private static void List(bool saving) => _toSave = saving;
    private static bool _toSave;

    /// <summary>
    /// Load Game lists the saves of all custom maps too, after the game's own; and in a custom map everything there is,
    /// this map's first. There Save Game shows the same list, or the others look lost; but they can't be saved over.
    /// </summary>
    private static void Listing(Il2CppSystem.Collections.Generic.List<string> __result)
    {
        try
        {
            Saves.Forget();
            if (__result is null || (Session.Playing is null ? _toSave || SceneManager.GetActiveScene().name != "main menu" : !Saves.Ours)) return;
            int own = __result.Count;
            var more = Saves.List();
            foreach (var name in more) __result.Add(name);
            Plugin.L.LogInfo($"{(_toSave ? "Save" : "Load")} Game: {own} saves, and {more.Count} from elsewhere.");
        }
        catch (Exception e) { Util.Warn("save list", e); }
    }

    private static void Listed(SaveSelectionMenu __instance)
    {
        try { Menu.FitSaves(__instance); }
        catch (Exception e) { Util.Warn("save list", e); }
    }

    /// <summary>A click in the list. A save from elsewhere is only shown where it's about saving.</summary>
    private static bool Picked(SaveSelectionMenu __instance, string savename) => !__instance.inSavingMode || !Saves.Shows(savename);

    /// <summary>The game goes to the level of a save: one of those that are shown from elsewhere, or in a custom map one of its own.</summary>
    private static bool Going(string saveName)
    {
        try
        {
            if (Session.Through) return true;
            if (!Saves.Shows(saveName)) return Session.Playing is null || Session.Resume(saveName);
            Session.FromMenu(saveName);
            return false;
        }
        catch (Exception e)
        {
            Plugin.L.LogError($"Loading failed: {e}");
            return false;
        }
    }

    /// <summary>
    /// Loading in a custom map. When the map has just started with a save (enteringScene), the game loads it; anything
    /// else that wants to load would put the save into the map as it is now, so the level loads afresh first.
    /// </summary>
    private static bool Load(bool enteringScene, string saveName)
    {
        if (Session.Playing is null) return true;
        if (enteringScene) return Saves.Resume is not null && Saves.Ours;
        try { SaveVersionController.goToSceneLastSavedIn(saveName, true); }
        catch (Exception e) { Plugin.L.LogError($"Loading failed: {e}"); }
        return false;
    }

    private static void Loaded(bool enteringScene)
    {
        if (Session.Playing is null || !enteringScene) return;
        try { Saves.Loaded(); }
        catch (Exception e) { Util.Warn("load", e); }
    }

    /// <summary>After her death the reload key brings back the map's save, or starts the map again.</summary>
    private static bool Dead(DEAD __instance)
    {
        if (Session.Playing is null) return true;
        try
        {
            bool again = Util.Alive(__instance.reloadKeybind) && __instance.reloadKeybind.justNowDown()
                         || Util.Alive(__instance.quickLoadKeybind) && __instance.quickLoadKeybind.justNowDown();
            if (!again) return true;
            __instance.enabled = false;
            Session.Again();
            return false;
        }
        catch (Exception e)
        {
            Util.Warn("death", e);
            return true;
        }
    }
}
