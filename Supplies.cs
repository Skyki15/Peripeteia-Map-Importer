using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>The items she has on her. A kind of item is the name of its object in the game and the one she sees.</summary>
internal static class Supplies
{
    /// <summary>Has she one of these on her?</summary>
    public static bool Has((string Prefab, string Name) item) => OnHer(item, false).Count > 0;

    /// <summary>Those of this kind she has on her, with or without the ones that are used up.</summary>
    public static List<ItemInfo> OnHer((string Prefab, string Name) item, bool full)
    {
        var those = new List<ItemInfo>();
        var all = GameObjects.Instance;
        var inv = Util.Alive(all) ? all.inventory3D : null;
        if (!Util.Alive(inv) || inv.itemsInInventory is not { } items) return those;
        foreach (var i in items)
        {
            if (!Util.Alive(i)) continue;
            string own = i.gameObject.name;
            // The game's copies are called "Janitor Key(Clone)".
            if ((own == item.Prefab || own.StartsWith(item.Prefab + "(", StringComparison.Ordinal) || (i.ItemName ?? "").Trim() == item.Name) && !(full && Empty(i))) those.Add(i);
        }
        return those;
    }

    /// <summary>Food, a medkit or the like that is used up. The game leaves it lying around then, and she can take it again.</summary>
    public static bool Empty(ItemInfo item) => item.GetComponent<ConsumableItem>() is { } c && Util.Alive(c) && c.canbeUsedUp && c.usedUp;

    /// <summary>Takes an item away from her for good, in the steps in which the game takes a keycard that works only once.</summary>
    public static void TakeAway(ItemInfo item)
    {
        var inv = GameObjects.Instance.inventory3D;
        Util.Try("Taking an item out of her hand", () => item.removeFromHotslots());
        inv.removeItem(item);
        Util.Try("Tidying up her inventory", () => inv.clear());
        foreach (var copy in new[] { item.InventoryCopy, item.previewCopy })
            if (Util.Alive(copy)) Object.Destroy(copy.gameObject);
        Object.Destroy(item.gameObject);
    }
}
