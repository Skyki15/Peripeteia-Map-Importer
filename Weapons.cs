using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>NPCs with another weapon than their own: "weapon", any gun of the game or of another mod.</summary>
internal static class Weapons
{
    private static readonly Dictionary<IntPtr, bool> Tried = new();

    public static void Clear() => Tried.Clear();

    /// <summary>
    /// The weapon in an NPC's hands instead of its own. Set before it starts: the game then makes it, loads it and puts it in
    /// its hand, as it does with its own ones.
    /// </summary>
    public static void Give(string map, Thing t, EnemyController ec)
    {
        string name = t.Text("weapon");
        if (name is "" or "0" || !Util.Alive(ec)) return;
        if (Things.ItemOf(name) is not { } kind)
        {
            Plugin.L.LogWarning($"{map}: no weapon called {name}, '{t.Text("name")}' at {t.Where} keeps its own.");
            return;
        }
        if (!Works(kind))
        {
            Plugin.L.LogWarning($"{map}: '{t.Text("name")}' at {t.Where} can't fight with '{name}', it keeps its own weapon.");
            return;
        }
        Bare(ec);
        ec.weapon = kind;
        Plugin.L.LogInfo($"'{t.Text("name")}' at {t.Where} holds '{kind.name}'.");
    }

    /// <summary>
    /// Can an NPC use it? A blade or a gun that takes no ammo does nothing in its hand. Some guns can't even start, and with one
    /// of those the game stops halfway through starting the NPC, and through saving later. So each is tried out by itself first.
    /// </summary>
    private static bool Works(GameObject kind)
    {
        if (Tried.TryGetValue(kind.Pointer, out bool works)) return works;
        var gun = kind.GetComponent<Shoot>();
        if (Util.Alive(gun) && !Util.Alive(kind.GetComponent<meleeWeapon>()) && gun.MagazineTypes is { Length: > 0 })
        {
            var copy = Object.Instantiate(kind.Cast<Object>())?.TryCast<GameObject>();
            try
            {
                copy.GetComponent<Shoot>().onStart();
                works = true;
            }
            catch (Exception e) { Plugin.L.LogInfo($"'{kind.name}' doesn't start: {e.Message.Split('\n')[0].Trim()}"); }
            finally { if (Util.Alive(copy)) Object.Destroy(copy); }
        }
        return Tried[kind.Pointer] = works;
    }

    /// <summary>After loading. The game has put the gun back into its hand, and made the NPC anew with all its parts.</summary>
    public static void Back(Thing t, EnemyController ec)
    {
        if (t.Text("weapon") is not ("" or "0") and var name && Util.Alive(ec) && Things.ItemOf(name) is { } kind && Works(kind)) Bare(ec);
    }

    /// <summary>Some hold something that is a part of them, a cigarette for example. It goes when they get a weapon.</summary>
    private static void Bare(EnemyController ec)
    {
        if (ec.weapon is not { } part || !Util.Alive(part)) return;
        if (!part.transform.IsChildOf(ec.transform.root) || Util.Alive(ec.attachedGun) && ec.attachedGun.gameObject.Pointer == part.Pointer) return;
        part.SetActive(false);
        Object.Destroy(part);
    }
}
