using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes;

namespace MapImporter;

/// <summary>Meshes, textures and the like made for a map. Unity never throws them away by itself: the next level does.</summary>
internal static class Made
{
    private static readonly List<UnityEngine.Object> All = new();

    public static T Add<T>(T o) where T : UnityEngine.Object
    {
        All.Add(o);
        return o;
    }

    /// <summary>Somebody else throws it away.</summary>
    public static void Forget(UnityEngine.Object o) => All.RemoveAll(x => x.Pointer == o.Pointer);

    public static void Clear()
    {
        foreach (var o in All)
            if (Util.Alive(o)) UnityEngine.Object.Destroy(o);
        All.Clear();
    }
}

internal static class Util
{
    /// <summary>The layers something can stand on: the walls', and the one the game has for glass.</summary>
    public const int Ground = 1 | 1 << 25;

    private static readonly Dictionary<string, float> LastWarn = new();

    /// <summary>True if the wrapper is usable and (for Unity objects) not destroyed.</summary>
    public static bool Alive(Il2CppObjectBase o)
    {
        if (o is null) return false;
        try
        {
            if (o.WasCollected) return false;
            if (o is UnityEngine.Object u) return u != null;
            return true;
        }
        catch { return false; }
    }

    /// <summary>How often the game's own memory cleaner has run.</summary>
    public static int GameCleanings() => Il2CppSystem.GC.CollectionCount(0);

    /// <summary>Logs a warning at most once every 10 seconds per key.</summary>
    public static void Warn(string key, Exception e)
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (LastWarn.TryGetValue(key, out var last) && now - last < 10f) return;
        LastWarn[key] = now;
        Plugin.L.LogWarning($"[{key}] {e.GetType().Name}: {e.Message}");
    }

    /// <summary>Runs one part of the work; if it fails, the rest goes on without it and the log says so.</summary>
    public static bool Try(string what, Action part)
    {
        try { part(); return true; }
        catch (Exception e)
        {
            Plugin.L.LogError($"{what} failed: {e}");
            return false;
        }
    }
}
