using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// The last words of a story, as at the end of the game itself: time stops, the screen goes black and says what the map
/// has to say, and the use key leads back to the main menu, or on to the next map.
/// </summary>
internal static class Ending
{
    private const float Fade = 1.5f, TextIn = 1f; // seconds

    private static End _end;
    private static float _wait, _age, _scale;
    private static bool _left;
    private static GameObject _screen;
    private static Image _black;
    private static Text _title, _text, _go;
    private static Keybind _key; // null: she has none for it, then any key does

    /// <summary>The ending is on the screen. Nothing can be saved, loaded or done any more.</summary>
    public static bool On { get; private set; }

    public static void Clear()
    {
        _end = null;
        On = _left = false;
        _screen = null; // the level takes it along
        _black = null;
        _title = _text = _go = null;
        _key = null;
    }

    /// <summary>It comes after its delay, once she isn't talking or in a menu.</summary>
    public static void Coming(End end)
    {
        if (_end is not null) return;
        _end = end;
        _wait = end.Delay;
        Plugin.L.LogInfo($"The ending '{end.Name}' comes in {end.Delay:0.#} seconds.");
    }

    /// <summary>She's talking, in her inventory or in a menu.</summary>
    public static bool Busy()
    {
        var all = GameObjects.Instance;
        return Util.Alive(all.timeControl) && all.timeControl.pause
               || Util.Alive(all.inventory3D) && all.inventory3D.invOn
               || Util.Alive(all.lootUI) && all.lootUI.lootOn
               || Util.Alive(all.convoPanel) && Util.Alive(all.convoPanel.convoUI) && all.convoPanel.convoUI.activeInHierarchy;
    }

    public static void Tick()
    {
        if (_end is null || _left) return;
        if (On) { Show(); return; }
        if (Session.Under || Busy()) return;
        var her = GameObjects.Instance.playerHealthScript;
        if (Util.Alive(her) && her.dead) return;
        if ((_wait -= Time.deltaTime) > 0f) return;
        On = true;
        Plugin.L.LogInfo($"The map '{Session.Playing.Name}' ends.");
        Util.Try("Stopping the game for the ending", Stop);
        if (!Util.Try("The ending's screen", Build)) Leave(); // never a black screen nobody gets out of
    }

    private static void Stop()
    {
        var all = GameObjects.Instance;
        var time = all.timeControl;
        _scale = 1f;
        if (Util.Alive(time))
        {
            if (Time.timeScale > 0f) _scale = Time.timeScale;
            time.Pause();
        }
        if (Util.Alive(all.playerShootScript)) all.playerShootScript.enabled = false;
        // The one the game itself uses. By its name it isn't always found: translations that change the texts in the game's own
        // files rename the keys as well, and who asks for "Interact" then gets a key that doesn't exist.
        var use = Util.Alive(all.objectHighlight) ? all.objectHighlight.interactBind : null;
        _key = Code(use) != KeyCode.None ? use : KeybindManager.getKeybind("Interact");
        if (Code(_key) == KeyCode.None) _key = null;
    }

    private static void Show()
    {
        _age += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        static float In(float from, float age, float takes) => Mathf.Clamp01((age - from) / takes);
        _black.color = new Color(0f, 0f, 0f, In(0f, _age, Fade));
        _title.color = Tint(1f, In(Fade, _age, TextIn));
        _text.color = Tint(0.85f, In(Fade + 0.5f, _age, TextIn));
        _go.color = Tint(0.6f, In(Fade + 2f, _age, TextIn));
        if (_age >= Fade + 2f && Pressed()) Leave();
    }

    private static bool Pressed() => _key is not null ? _key.justNowDown() : Input.anyKeyDown;

    /// <summary>The key itself. The game has two places for each in its options, and the first may be empty.</summary>
    private static KeyCode Code(Keybind key)
    {
        var codes = key?.codes;
        for (int i = 0; codes is not null && i < codes.Length; i++)
            if (codes[i] != KeyCode.None) return codes[i];
        return KeyCode.None;
    }

    private static Color Tint(float grey, float seen) => new(grey, grey * 0.97f, grey * 0.92f, seen);

    private static void Leave()
    {
        _left = true;
        // As it was before: the way to another level stops the time by itself.
        Util.Try("Letting the time go on", () =>
        {
            var time = GameObjects.Instance.timeControl;
            if (!Util.Alive(time)) return;
            time.keptTimeScale = _scale;
            time.unPause();
        });
        if (_end.Map.Length > 0)
        {
            var to = Maps.Find().Find(m => m.Name.Equals(_end.Map, StringComparison.OrdinalIgnoreCase));
            if (to is null) Plugin.L.LogWarning($"{Session.Playing.Name}: there is no map called '{_end.Map}' to go on to, so it's back to the main menu.");
            else
            {
                Session.Go(to);
                if (Session.Under) return;
            }
        }
        Session.Leave();
    }

    // ------------------------------------------------------------------ the screen

    private static void Build()
    {
        _age = 0f;
        // Above everything of the game's but its loading screen.
        _screen = new GameObject("Map ending") { layer = 5 };
        var canvas = _screen.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 4000;
        canvas.scaleFactor = Mathf.Max(0.5f, Screen.height / 720f); // so it's always 720 units high

        var back = Part("Black", 0f, 0f);
        back.anchorMin = Vector2.zero;
        back.anchorMax = Vector2.one;
        back.sizeDelta = Vector2.zero;
        _black = back.gameObject.AddComponent<Image>();
        _black.color = Color.clear;
        _black.raycastTarget = false;

        var like = Font();
        string title = _end.Title.Length > 0 ? _end.Title : _end.Text.Length > 0 ? "" : "The End";
        _title = Label(title, 44, 110f, 160f, TextAnchor.LowerCenter, like);
        _text = Label(_end.Text, 22, -110f, 240f, TextAnchor.UpperCenter, like);
        // Word for word as the game writes it, so that translations know it. Some of them put the key in brackets.
        _go = Label($"Press {KeyName()} to continue.", 16, -300f, 40f, TextAnchor.MiddleCenter, like);
    }

    /// <summary>The font of the game's own messages.</summary>
    private static Font Font()
    {
        var log = GameObjects.Instance.questLog;
        if (Util.Alive(log) && Util.Alive(log.logMessage) && Util.Alive(log.logMessage.logText)) return log.logMessage.logText.font;
        var any = Object.FindObjectOfType<Text>(true);
        return Util.Alive(any) ? any.font : null;
    }

    private static string KeyName()
    {
        string name = null;
        if (_key is null) return "any key";
        Util.Try("The use key's name", () => name = KeybindManager.KeyCodeName(Code(_key)));
        return string.IsNullOrWhiteSpace(name) ? "the use key" : name.Trim();
    }

    private static RectTransform Part(string name, float y, float height)
    {
        var go = new GameObject(name) { layer = 5 };
        var place = go.AddComponent<RectTransform>();
        place.SetParent(_screen.transform, false);
        place.anchorMin = place.anchorMax = place.pivot = new Vector2(0.5f, 0.5f);
        place.anchoredPosition = new Vector2(0f, y);
        place.sizeDelta = new Vector2(900f, height);
        return place;
    }

    private static Text Label(string text, int size, float y, float height, TextAnchor where, Font font)
    {
        var label = Part("Text", y, height).gameObject.AddComponent<Text>();
        label.font = font;
        label.fontSize = size;
        label.alignment = where;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
        label.color = Color.clear;
        label.text = text;
        return label;
    }
}
