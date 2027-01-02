using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// Puts the papers and books of a map into the level. The arena has a book of the game's own loaded, and the window it's read
/// in, but none of its papers: a sheet is made here.
/// </summary>
internal static class Papers
{
    private const float Wide = 0.32f, High = 0.45f; // metres, a little more than life, so that it's seen
    private const float Near = 1f; // metres from the point to the floor or wall it's put on

    private static Material _sheet;
    private static Mesh _flat;
    private static Font _plain;

    public static void Clear()
    {
        _sheet = null;
        _flat = null;
        _plain = null;
    }

    public static void Put(Level level, List<Thing> things, Transform root)
    {
        var wanted = things.Where(t => t.Is("note")).ToList();
        if (wanted.Count == 0) return;
        var all = GameObjects.Instance;
        var window = Util.Alive(all) ? all.readable : null;
        var page = Util.Alive(window) ? window.GetComponentInChildren<Text>(true) : null;
        if (!Util.Alive(page)) { Plugin.L.LogWarning($"{level.Entry.Name}: the game's window for papers isn't there, so there are no notes."); return; }
        if (!Util.Alive(_plain)) _plain = page.font; // before the first paper changes it
        var book = Resources.FindObjectsOfTypeAll(Il2CppType.Of<newspaper>()).Select(o => o?.TryCast<newspaper>())
            .FirstOrDefault(n => Util.Alive(n) && !n.gameObject.scene.IsValid() && Util.Alive(n.GetComponent<MeshFilter>()) && Util.Alive(n.GetComponent<BoxCollider>()));
        if (book is null) Plugin.L.LogWarning("The game's own book isn't loaded: books are papers, in plain letters.");
        Physics.SyncTransforms();
        int put = 0;
        foreach (var t in wanted)
            Util.Try($"The note at {t.Where}", () =>
            {
                string text = t.Text("text").Replace("\\n", "\n");
                if (text.Length == 0) { Plugin.L.LogWarning($"{level.Entry.Name}: the note at {t.Where} has no text, left out."); return; }
                bool isBook = t.Text("look", "paper").Equals("book", StringComparison.OrdinalIgnoreCase);
                var go = isBook && book is not null ? Book(t, book) : Sheet(t, level);
                go.transform.SetParent(root, true);

                var p = go.AddComponent<newspaper>();
                p.UIObject = window.gameObject; // first of all: the game asks it all the time
                p.TextObject = page;
                p.SpriteObject = Util.Alive(window.img) ? window.img : window.GetComponentInChildren<Image>(true);
                p.audiosource = window.GetComponent<AudioSource>();
                p.Textstring = text;
                p.color = Color.white;
                p.textsize = 26;
                p.fonttouse = book is null || !Util.Alive(book.fonttouse) || Spoiled(text) ? _plain : book.fonttouse;
                if (book is not null)
                {
                    p.imagetouse = book.imagetouse;
                    p.clip = book.clip;
                }
                var use = Parts.Usable(go, t.Text("title", isBook ? "Book" : "Note"));
                use.customInteractionName = t.Text("prompt", "read");
                p.frobb = go.GetComponent<frob>();
                Notes.Add(t, p, use);
                Things.Placed.Add((t, go));
                put++;
            });
        Plugin.L.LogInfo($"Notes: {put} of {wanted.Count} placed.");
    }

    /// <summary>The game's typewriter letters lose some accents, and it has none but Latin ones: a text with such letters gets plain ones.</summary>
    private static bool Spoiled(string text) => text.Any(c => c > '~' && (char.IsLetter(c) || c is '\u00ab' or '\u00bb') && "\u00e1\u00e4\u00e5\u00e6\u00e9\u00eb\u00ed\u00ef\u00f1\u00f3\u00f6\u00f8\u0153\u00fa\u00fc\u00fd\u00ff\u00c1\u00c4\u00c5\u00c6\u00c9\u00cb\u00cd\u00cf\u00d1\u00d3\u00d6\u00d8\u00da\u00dc\u00dd\u0178".IndexOf(c) < 0);

    /// <summary>The floor under the point, or the wall behind it: a point can only be set to the grid.</summary>
    private static bool On(Vector3 at, Vector3 away, out RaycastHit hit) =>
        Physics.Raycast(at + away * 0.1f, -away, out hit, Near + 0.1f, Util.Ground, QueryTriggerInteraction.Ignore);

    private static (Vector3 At, Quaternion Turn) Lying(Thing t)
    {
        var turn = Quaternion.Euler(0f, t.Yaw, 0f);
        if (!On(t.At, Vector3.up, out var hit)) return (t.At, turn);
        return (hit.point, hit.normal.y > 0.5f ? Quaternion.FromToRotation(Vector3.up, hit.normal) * turn : turn);
    }

    private static GameObject Book(Thing t, newspaper of)
    {
        var (at, turn) = Lying(t);
        var room = of.GetComponent<BoxCollider>();
        var size = of.transform.localScale;
        turn *= Quaternion.Euler(-90f, 0f, 0f); // it's made standing
        var go = new GameObject("Map book") { layer = 0 };
        go.transform.localScale = size;
        go.transform.SetPositionAndRotation(at - turn * Vector3.Scale(size, room.center - new Vector3(0f, 0f, room.size.z / 2f)), turn);
        go.AddComponent<MeshFilter>().sharedMesh = of.GetComponent<MeshFilter>().sharedMesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = of.GetComponent<MeshRenderer>().sharedMaterial;
        var box = go.AddComponent<BoxCollider>();
        box.center = room.center;
        box.size = room.size;
        return go;
    }

    private static GameObject Sheet(Thing t, Level level)
    {
        Vector3 at;
        Quaternion turn;
        if (t.Text("look").Equals("wall", StringComparison.OrdinalIgnoreCase))
        {
            var front = Quaternion.Euler(0f, t.Yaw, 0f) * Vector3.forward;
            at = On(t.At, front, out var hit) ? hit.point : t.At;
            turn = Quaternion.LookRotation(Vector3.up, front);
        }
        else (at, turn) = Lying(t);
        var go = new GameObject("Map paper") { layer = 0 };
        go.transform.SetPositionAndRotation(at + turn * new Vector3(0f, 0.006f, 0f), turn);
        go.AddComponent<MeshFilter>().sharedMesh = Flat();
        go.AddComponent<MeshRenderer>().sharedMaterial = Look(level);
        go.AddComponent<BoxCollider>().size = new Vector3(Wide, 0.01f, High);
        return go;
    }

    /// <summary>A sheet lying on its back, its upper edge forward.</summary>
    private static Mesh Flat()
    {
        if (Util.Alive(_flat)) return _flat;
        const float x = Wide / 2f, z = High / 2f;
        return _flat = World.MeshOf("paper", new() { -x, 0, -z, -x, 0, z, x, 0, z, x, 0, -z }, new() { 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0 },
            new() { 1, 0, 0, -1, 1, 0, 0, -1, 1, 0, 0, -1, 1, 0, 0, -1 }, new() { 0, 0, 0, 1, 1, 1, 1, 0 }, new() { 0, 1, 2, 0, 2, 3 });
    }

    private static Material Look(Level level)
    {
        if (Util.Alive(_sheet)) return _sheet;
        const int w = PaperPicture.Wide, h = PaperPicture.High;
        var px = PaperPicture.Draw();
        var t = Made.Add(new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = "Map paper", hideFlags = HideFlags.DontSave });
        var colours = new Il2CppStructArray<Color32>(w * h);
        for (int i = 0; i < px.Length; i++) colours[i] = new Color32(px[i].R, px[i].G, px[i].B, 255);
        t.SetPixels32(colours);
        t.Apply(true, false);
        t.wrapMode = TextureWrapMode.Clamp;
        return _sheet = (level.Looks ?? new Looks(_ => null)).Make("Map paper", t, false, Color.white, 0f);
    }
}
