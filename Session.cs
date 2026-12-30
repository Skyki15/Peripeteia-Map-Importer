using System;
using UnityEngine.SceneManagement;

namespace MapImporter;

/// <summary>Which map is about to be played, and which one is being played.</summary>
internal static class Session
{
    /// <summary>The level a map is put into: the smallest with every NPC and item of the game loaded.</summary>
    public const string Host = "arena";

    /// <summary>The next time the arena loads, it becomes this map.</summary>
    public static MapEntry Next;

    /// <summary>The map being played (null: a level of the game's own).</summary>
    public static MapEntry Playing { get; private set; }

    public static void Loaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return; // the inventory and the like, loaded on top
        Playing = null;
        Util.Try("Clearing the last map away", () =>
        {
            BigMap.Stop();
            Nav.Clear();
            Made.Clear();
        });
        var next = Next;
        if (next is null) return;
        if (scene.name != Host)
        {
            // Something on the way there. Back in the main menu it's another matter: the map was given up.
            if (Util.Alive(UnityEngine.Object.FindObjectOfType<MainMenu>())) Next = null;
            return;
        }
        Next = null;
        Playing = next; // already now: nothing may be saved while it's built
        if (!World.Build(scene, next)) { Playing = null; return; }
        Util.Try("Switching off saving", () =>
        {
            foreach (var s in UnityEngine.Object.FindObjectsOfType<SaveHandler>()) s.blockSavesOnThisScene = true;
        });
    }

    /// <summary>Plays the same map again from the start (the file is read again too).</summary>
    public static void Restart()
    {
        if (Playing is null || Next is not null) return; // already on its way
        Plugin.L.LogInfo($"Starting '{Playing.Name}' again.");
        Next = Playing;
        SaveVersionController.RestartSceneNoSave(SceneManager.GetActiveScene());
    }
}
