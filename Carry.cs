using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// What she has on her goes along to the next map: items, money, implants and her health. The game has all it needs for
/// that, for the way home from its levels: it packs everything before the level goes, and unpacks it in the next one.
/// Its own way there would do more, though (it unlocks its levels), so only these two halves are used.
/// </summary>
internal static class Carry
{
    /// <summary>Something is packed and hasn't been unpacked yet.</summary>
    public static bool On { get; private set; }

    private static float _until;

    /// <summary>The game is still putting the things into her inventory, one after the other.</summary>
    public static bool Busy => Time.time < _until;

    /// <summary>Before the map is left.</summary>
    public static void Pack()
    {
        var all = GameObjects.Instance;
        var inv = Util.Alive(all) ? all.inventory3D : null;
        if (!Util.Alive(inv)) return;
        On = true; // from here on there may be something to clear away
        inv.sellItemsOnTransition = false; // at the end of some of the game's levels the loot is sold
        inv.MoveItemsForLevelTransition();
        SaveSystem.SavedMoneyEA = inv.Money;
        SaveSystem.useSavedMoneyEA = true;
        Plugin.L.LogInfo($"She takes {Count} items and {inv.Money} money along.");
    }

    /// <summary>In the next map, once her inventory is there. False: it isn't yet.</summary>
    public static bool Unpack()
    {
        var all = GameObjects.Instance;
        var inv = Util.Alive(all) ? all.inventory3D : null;
        if (!Util.Alive(inv) || !inv.started) return false;
        int count = Count;
        On = false;
        _until = Time.time + 0.7f + 0.03f * count; // the game takes 0.4 seconds, and 0.02 more for each
        inv.RetrieveItemsFromLevelTransition();
        Plugin.L.LogInfo($"She has brought {count} items and {inv.Money} money.");
        return true;
    }

    /// <summary>Nothing goes along after all: what is packed goes, so that none of it turns up in the game's own levels.</summary>
    public static void Drop()
    {
        On = false;
        if (SaveSystem.itemsBeingTransferred is { } items)
            for (int i = 0; i < items.Count; i++)
                if (Util.Alive(items[i])) Object.Destroy(items[i].gameObject);
        SaveSystem.itemsBeingTransferred = null;
        SaveSystem.transferProtectedIds?.Clear();
        SaveSystem.retrieveFromTransferInventoryScene = false;
        SaveSystem.useSavedMoneyEA = false;
        SaveSystem.SavedMoneyEA = -1;
        AugSelect.DiscardTransitionPersist();
        PlayerHealth.hasPersistedHealth = false;
    }

    private static int Count => SaveSystem.itemsBeingTransferred?.Count ?? 0;
}
