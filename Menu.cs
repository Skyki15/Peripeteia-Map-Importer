using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// "Custom maps" on the main menu, under Load Game, and the list it opens. Both are copies of the game's own: the button
/// of Load Game, the list of the level select screen.
/// </summary>
internal static class Menu
{
    private const string ButtonName = "MI_CustomMaps", ScreenName = "MI_CustomMapsScreen";
    private const string Title = "Custom maps";

    private static GameObject _button, _screen, _levels;
    private static readonly List<Button> Slots = new();
    private static Button _back;
    private static List<MapEntry> _maps = new();
    private static int _page;
    private static float _next;
    private static bool _warned;
    private static readonly List<UnityAction> Keep = new(); // Unity only holds the game's side of these

    public static void Tick(MainMenu menu)
    {
        if (Util.Alive(_button) || !Util.Alive(menu) || !menu.isOnStartScreen) return;
        float now = Time.realtimeSinceStartup;
        if (now < _next) return;
        _next = now + 0.5f;

        var canvas = menu.startScreenCanvas;
        if (!Util.Alive(canvas) || !canvas.activeInHierarchy) return;
        var load = Named(canvas, "Load");
        if (load is null)
        {
            if (!_warned) Plugin.L.LogWarning("No Load Game button found on the main menu, so there's no Custom maps button.");
            _warned = true;
            return;
        }
        Keep.Clear();
        _button = Add(load, canvas);
        Plugin.L.LogInfo("Main menu: added the Custom maps button under Load Game.");
    }

    private static Button Named(GameObject under, string name)
    {
        foreach (var b in under.GetComponentsInChildren<Button>(true))
            if (b.gameObject.name == name) return b;
        return null;
    }

    /// <summary>A copy of Load Game one place below it; what was below moves down one place.</summary>
    private static GameObject Add(Button load, GameObject canvas)
    {
        var parent = load.transform.parent;
        var own = load.transform.localPosition;
        var column = new List<Transform>();
        foreach (var b in canvas.GetComponentsInChildren<Button>(true))
            if (b.transform.parent.Pointer == parent.Pointer && Mathf.Abs(b.transform.localPosition.x - own.x) < 5f) column.Add(b.transform);
        var below = column.Where(t => t.localPosition.y < own.y - 1f).ToList();
        float step = below.Count > 0 ? own.y - below.Max(t => t.localPosition.y) : 40f;
        foreach (var t in below) t.localPosition += new Vector3(0f, -step, 0f);

        var go = Object.Instantiate(load.gameObject, parent);
        go.name = ButtonName;
        go.transform.SetSiblingIndex(load.transform.GetSiblingIndex() + 1);
        go.transform.localPosition = own + new Vector3(0f, -step, 0f);
        Set(go.GetComponent<Button>(), Title, () => Open(canvas));
        go.SetActive(true);
        return go;
    }

    /// <summary>Gives a copied button its own label and click. Its hover effects stay.</summary>
    private static void Set(Button b, string label, Action click)
    {
        var text = b.GetComponentInChildren<Text>(true);
        if (Util.Alive(text)) text.text = label;
        b.onClick = new Button.ButtonClickedEvent();
        if (click is not null)
        {
            var action = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() =>
            {
                try { click(); }
                catch (Exception e) { Util.Warn("menu click", e); }
            }));
            Keep.Add(action);
            b.onClick.AddListener(action);
        }
        foreach (var et in b.GetComponentsInChildren<EventTrigger>(true))
        {
            var list = et.triggers;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].eventID is EventTriggerType.PointerClick or EventTriggerType.Submit) list.RemoveAt(i);
        }
    }

    // ------------------------------------------------------------------ the list

    private static void Open(GameObject start)
    {
        if (!Util.Alive(_screen) && !Make(start)) return;
        _maps = Maps.Find();
        _page = 0;
        Fill();
        start.SetActive(false);
        _screen.SetActive(true);
    }

    private static bool Make(GameObject start)
    {
        _levels = null;
        var ui = start.transform.parent;
        var found = ui != null ? ui.Find("LevelSelectCanvas") : null;
        if (found != null) _levels = found.gameObject;
        else
            foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<GraphicRaycaster>()))
            {
                var r = obj?.TryCast<GraphicRaycaster>();
                if (Util.Alive(r) && r.gameObject.name == "LevelSelectCanvas" && r.gameObject.scene.IsValid()) _levels = r.gameObject;
            }
        if (!Util.Alive(_levels))
        {
            Plugin.L.LogWarning("The game's level select screen wasn't found, so the map list can't be shown.");
            return false;
        }

        bool on = _levels.activeSelf;
        _screen = Object.Instantiate(_levels, _levels.transform.parent);
        _screen.name = ScreenName;
        _screen.SetActive(false);
        if (on) Plugin.L.LogInfo("The level select screen was open while it was copied.");
        var ray = _screen.GetComponent<GraphicRaycaster>();
        if (Util.Alive(ray)) ray.enabled = true;

        // The column of levels becomes the places of the list, from top to bottom; the rest goes.
        _back = Named(_screen, "Back");
        Slots.Clear();
        var x = _back.transform.localPosition.x;
        foreach (var b in _screen.GetComponentsInChildren<Button>(true))
        {
            if (b.Pointer == _back.Pointer) continue;
            if (Mathf.Abs(b.transform.localPosition.x - x) < 5f && b.transform.localPosition.y > _back.transform.localPosition.y) Slots.Add(b);
            else b.gameObject.SetActive(false);
        }
        Slots.Sort((a, b) => b.transform.localPosition.y.CompareTo(a.transform.localPosition.y));
        foreach (var b in Slots)
        {
            var t = b.GetComponentInChildren<Text>(true);
            if (Util.Alive(t)) Fit(t);
        }
        Set(_back, "Back", () =>
        {
            _screen.SetActive(false);
            start.SetActive(true);
        });
        Plugin.L.LogInfo($"Map list made with {Slots.Count} places.");
        return true;
    }

    /// <summary>A long name gets smaller instead of running off the button.</summary>
    private static void Fit(Text t)
    {
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.resizeTextMaxSize = t.fontSize;
        t.resizeTextMinSize = 6;
        t.resizeTextForBestFit = true;
    }

    /// <summary>
    /// The game's list of saves is on the screen. The names of those from elsewhere are longer than its own; and where it's
    /// about saving they are grey, there they can't be picked.
    /// </summary>
    public static void FitSaves(SaveSelectionMenu list)
    {
        if (!Util.Alive(list.content) || list.saveNamesAndButtons is not { } names) return;
        // The saves are at the end of the list, "New save" is above them. (Their labels may be translated by now.)
        var buttons = list.content.GetComponentsInChildren<Button>(true);
        int above = buttons.Length - names.Count;
        for (int i = 0; above >= 0 && i < names.Count; i++)
        {
            if (!Saves.Shows(names[i].saveName)) continue;
            var b = buttons[above + i];
            var t = b.GetComponentInChildren<Text>(true);
            if (Util.Alive(t)) Fit(t);
            if (!list.inSavingMode) continue;
            b.interactable = false;
            if (Util.Alive(t)) t.color = new Color(t.color.r, t.color.g, t.color.b, t.color.a * 0.45f);
        }
    }

    private static void Fill()
    {
        // More maps than places: the last place turns the page.
        bool pages = _maps.Count > Slots.Count;
        int per = pages ? Slots.Count - 1 : Slots.Count;
        int first = _page * per;
        for (int i = 0; i < Slots.Count; i++)
        {
            var b = Slots[i];
            if (pages && i == per)
            {
                Set(b, "More...", () =>
                {
                    _page = (_page + 1) * per >= _maps.Count ? 0 : _page + 1;
                    Fill();
                });
                b.gameObject.SetActive(true);
                continue;
            }
            int n = first + i;
            bool used = n < _maps.Count;
            if (used)
            {
                var map = _maps[n];
                Set(b, map.Name, () => Play(map, b));
            }
            else if (_maps.Count == 0 && i == 0) Set(b, "No maps yet", null);
            b.gameObject.SetActive(used || _maps.Count == 0 && i == 0);
        }
    }

    /// <summary>
    /// Starts a map the way the game starts the arena: by its own button on the level select screen (new game, fade,
    /// loading screen). What the arena becomes is decided once it has loaded.
    /// </summary>
    private static void Play(MapEntry map, Button b)
    {
        try { Maps.Check(map); }
        catch (Exception e)
        {
            Plugin.L.LogError($"The map '{map.Name}' can't be read: {e.Message}.");
            var text = b.GetComponentInChildren<Text>(true);
            if (Util.Alive(text)) text.text = map.Name + ": broken, see log";
            return;
        }
        var arena = Named(_levels, Session.Host);
        if (arena is null)
        {
            Plugin.L.LogWarning("The arena's button on the level select screen wasn't found, so the map can't be started.");
            return;
        }
        Session.Start(map);
        var ray = _screen.GetComponent<GraphicRaycaster>();
        if (Util.Alive(ray)) ray.enabled = false; // one click is enough
        Plugin.L.LogInfo($"Starting the map '{map.Name}'.");
        arena.onClick.Invoke();
    }
}
