using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace MapImporter;

/// <summary>
/// All of the game's metal keys share one material, as smooth as a mirror. The windows for items have nothing to reflect,
/// nor does the sky of our maps, so a key in a pocket or a locker was black on black and she couldn't find it. While a
/// custom map is played, it's less of a mirror and shows its own colour.
/// </summary>
internal static class KeyLook
{
    private const string Metal = "gcgmetallic", Metallic = "_Metallic", Smooth = "_Smoothness";

    private static readonly List<(Material Is, float Metallic, float Smooth)> Changed = new();

    public static void Show()
    {
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>()))
        {
            var m = o?.TryCast<Material>();
            if (!Util.Alive(m) || !string.Equals(m.name.Trim(), Metal, StringComparison.Ordinal)) continue;
            Changed.Add((m, m.GetFloat(Metallic), m.GetFloat(Smooth)));
            m.SetFloat(Metallic, 0.25f);
            m.SetFloat(Smooth, 0.5f);
        }
        Plugin.L.LogInfo($"Metal keys: {Changed.Count} material{(Changed.Count == 1 ? "" : "s")} made visible.");
    }

    /// <summary>For the game's own levels everything is as it was.</summary>
    public static void Clear()
    {
        foreach (var (m, metallic, smooth) in Changed)
        {
            if (!Util.Alive(m)) continue;
            m.SetFloat(Metallic, metallic);
            m.SetFloat(Smooth, smooth);
        }
        Changed.Clear();
    }
}
