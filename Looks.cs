using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// Textures and materials of a map. The materials are copies of the game's own HDRP/Lit ones: the game only has the
/// shader variants its own materials use, so a new material could come out black or like a mirror.
/// </summary>
internal sealed class Looks
{
    private readonly Func<string, string> _file;
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Material> _materials = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _glass = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seeThrough = new(StringComparer.OrdinalIgnoreCase);
    private readonly Texture2D _flat, _mask;
    private readonly Material _solid, _holes;
    private Material _clear;
    private bool _lookedForClear;
    public readonly SortedSet<string> Missing = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Pictures saved as if they could be see-through, without being it anywhere.</summary>
    public readonly SortedSet<string> Whole = new(StringComparer.OrdinalIgnoreCase);

    public Looks(Func<string, string> file)
    {
        _file = file;
        _flat = Plain(new Color32(128, 128, 255, 255), "Map flat normal");
        // Not metal, nothing in shadow, no gloss at all: even a little made the ground pale toward the sun at a flat angle.
        _mask = Plain(new Color32(0, 255, 0, 0), "Map surface");
        _solid = Template(Kind.Solid);
        _holes = Template(Kind.Holes);
    }

    /// <summary>A texture's size in pixels (what the editor measures its position in).</summary>
    public (int w, int h) Size(string name)
    {
        if (Mesher.Kind(name) != Surface.Both) return (64, 64);
        var t = Texture(name);
        return (Math.Max(1, t.width), Math.Max(1, t.height));
    }

    private Texture2D Texture(string name)
    {
        if (_textures.TryGetValue(name, out var have)) return have;
        Texture2D t = null;
        string file = _file(name);
        if (file is not null)
        {
            var bytes = File.ReadAllBytes(file);
            t = Decode(bytes, name);
            if (t is not null && HasAlpha(bytes)) _seeThrough.Add(name);
        }
        if (t is null)
        {
            Missing.Add(name);
            t = Checks();
        }
        _textures[name] = t;
        return t;
    }

    /// <summary>An image file (PNG or JPG) as a texture, or null.</summary>
    public static Texture2D Decode(byte[] bytes, string name)
    {
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "Map " + name, hideFlags = HideFlags.DontSave };
        bool ok = false;
        try { ok = ImageConversion.LoadImage(t, bytes, false); }
        catch (Exception e) { Util.Warn("image", e); }
        if (!ok || t.width < 1)
        {
            Object.Destroy(t);
            return null;
        }
        Made.Add(t);
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = 8;
        return t;
    }

    /// <summary>Whether a PNG has see-through pixels stored with it (its colour type says so).</summary>
    public static bool HasAlpha(byte[] png) => png.Length > 26 && png[0] == 0x89 && png[1] == (byte)'P' && png[25] is 4 or 6;

    public Material Material(string name)
    {
        if (_materials.TryGetValue(name, out var have)) return have;
        var t = Texture(name);
        if (IsGlass(name)) return _materials[name] = Glass(name);
        bool holes = _seeThrough.Contains(name) && Pierced(t, 0.5f);
        if (!holes && _seeThrough.Contains(name)) Whole.Add(name);
        var m = Make(name, t, holes, Color.white, 0.5f);
        _materials[name] = m;
        return m;
    }

    /// <summary>
    /// A material for water: see-through and smooth. <paramref name="cover"/> is how much it hides, from 0 to 1. Without a
    /// see-through material of the game's to copy it becomes a normal one.
    /// </summary>
    public Material Water(string name, float cover)
    {
        string key = $"water {cover:0.00} {name}";
        if (_materials.TryGetValue(key, out var have)) return have;
        return _materials[key] = Clear(key, Texture(name), Color.white, cover, 0.75f);
    }

    /// <summary>Is this texture one of glass: called so, and see-through without being a hole?</summary>
    public bool IsGlass(string name)
    {
        if (_glass.TryGetValue(name, out bool is_)) return is_;
        var t = Mesher.Kind(name) == Surface.Both && Stuff.Of(name) == Stuff.Glass ? Texture(name) : null;
        return _glass[name] = t is not null && _seeThrough.Contains(name) && Faint(t);
    }

    /// <summary>Does a picture say itself how see-through it is?</summary>
    public static bool Faint(Texture2D picture) => PaneShape.Faint(Small(picture).Select(c => c.a).ToArray());

    /// <summary>
    /// Has a picture holes in it? Most programs save a PNG as if it could, and the game's materials for holes are more
    /// work for the graphics card, and some of them take no bullet holes.
    /// </summary>
    public static bool Pierced(Texture2D picture, float cutoff)
    {
        var px = Small(picture, 512);
        var alphas = new byte[px.Length];
        for (int i = 0; i < alphas.Length; i++) alphas[i] = px[i].a;
        return PaneShape.Pierced(alphas, px.Length < picture.width * picture.height, cutoff);
    }

    /// <summary>A material for a window: as see-through as its picture says, or mostly if that is solid.</summary>
    public Material Glass(string name)
    {
        string key = "glass " + name;
        if (_materials.TryGetValue(key, out var have)) return have;
        var t = Texture(name);
        return _materials[key] = Glass(key, t, Color.white, _seeThrough.Contains(name) ? 1f : 0.25f);
    }

    public Material Glass(string name, Texture2D picture, Color tint, float cover) => Clear(name, picture, tint, cover, 0.95f);

    /// <summary>Something see-through and smooth, which hides <paramref name="cover"/> of what's behind it (0 to 1).</summary>
    private Material Clear(string name, Texture2D picture, Color tint, float cover, float smooth)
    {
        if (!_lookedForClear)
        {
            _lookedForClear = true;
            _clear = Template(Kind.Clear);
        }
        bool clear = Util.Alive(_clear);
        var m = Make(name, picture, false, new Color(tint.r, tint.g, tint.b, clear ? Mathf.Clamp(cover, 0.05f, 1f) : 1f), 0.5f, clear ? _clear : null);
        if (!Util.Alive(m)) return m;
        void Num(string slot, float v) { if (m.HasProperty(slot)) m.SetFloat(slot, v); }
        Num("_SmoothnessRemapMin", smooth); // the plain mask says "none at all": this is what it stands for here
        Num("_SmoothnessRemapMax", smooth);
        Num("_Smoothness", smooth);
        Num("_CullMode", 2f); // its other side is a side of its own
        Num("_CullModeForward", 2f);
        return m;
    }

    /// <summary>One of a picture's smaller copies: it says the same as millions of pixels.</summary>
    public static Color32[] Small(Texture2D picture, int size = 64)
    {
        int small = 0;
        while (small < picture.mipmapCount - 1 && Math.Max(picture.width, picture.height) >> small > size) small++;
        return picture.GetPixels32(small);
    }

    /// <summary>A material with this picture (none: just the colour). With holes, pixels fainter than the cutoff are left out.</summary>
    public Material Make(string name, Texture2D picture, bool holes, Color tint, float cutoff, Material from = null)
    {
        from ??= holes && Util.Alive(_holes) ? _holes : _solid;
        if (!Util.Alive(from)) return null;
        var m = Made.Add(new Material(from) { name = name, hideFlags = HideFlags.DontSave });

        void Map(string slot, Texture t)
        {
            if (!m.HasProperty(slot)) return;
            m.SetTexture(slot, t);
            m.SetTextureScale(slot, Vector2.one);
            m.SetTextureOffset(slot, Vector2.zero);
        }
        void Num(string slot, float v) { if (m.HasProperty(slot)) m.SetFloat(slot, v); }
        void Col(string slot, Color c) { if (m.HasProperty(slot)) m.SetColor(slot, c); }

        Map("_BaseColorMap", picture);
        Map("_MainTex", picture);
        Col("_BaseColor", tint);
        Col("_Color", tint);
        Map("_MaskMap", _mask);
        Num("_Metallic", 0f);
        Num("_Smoothness", 0f);
        Num("_MetallicRemapMin", 0f);
        Num("_MetallicRemapMax", 1f);
        Num("_SmoothnessRemapMin", 0f);
        Num("_SmoothnessRemapMax", 1f);
        Num("_AORemapMin", 0f);
        Num("_AORemapMax", 1f);
        Num("_AlphaRemapMin", 0f);
        Num("_AlphaRemapMax", 1f);
        Map("_NormalMap", _flat);
        Num("_NormalScale", 1f);
        Col("_EmissiveColor", Color.black);
        Map("_EmissiveColorMap", null);
        Num("_UVBase", 0f);
        if (m.HasProperty("_UVMappingMask")) m.SetVector("_UVMappingMask", new Vector4(1f, 0f, 0f, 0f));
        // A copied material that cuts holes, on a texture without any: a cutoff of 0 cuts nothing.
        Num("_AlphaCutoffEnable", holes ? 1f : 0f);
        Num("_AlphaCutoff", holes ? cutoff : 0f);
        Num("_AlphaCutoffShadow", holes ? cutoff : 0f);
        Num("_UseShadowThreshold", 0f);
        if (holes) m.EnableKeyword("_ALPHATEST_ON");
        return m;
    }

    // Features that change how a material looks or how its texture lies: a game material with one of them isn't copied.
    private static readonly string[] Unwanted =
    {
        "_DETAIL_MAP", "_HEIGHTMAP", "_PIXEL_DISPLACEMENT", "_VERTEX_DISPLACEMENT",
        "_TESSELLATION_DISPLACEMENT", "_DEPTHOFFSET_ON", "_MAPPING_PLANAR", "_MAPPING_TRIPLANAR",
        "_EMISSIVE_MAPPING_PLANAR", "_EMISSIVE_MAPPING_TRIPLANAR", "_MATERIAL_FEATURE_SUBSURFACE_SCATTERING",
        "_MATERIAL_FEATURE_TRANSMISSION", "_MATERIAL_FEATURE_ANISOTROPY", "_MATERIAL_FEATURE_IRIDESCENCE",
        "_MATERIAL_FEATURE_SPECULAR_COLOR", "_MATERIAL_FEATURE_CLEAR_COAT", "_BENTNORMALMAP", "_TANGENTMAP",
        "_ANISOTROPYMAP", "_SUBSURFACE_MASK_MAP", "_THICKNESSMAP", "_IRIDESCENCE_THICKNESSMAP", "_SPECULARCOLORMAP",
        "_TRANSMITTANCECOLORMAP", "_REQUIRE_UV2", "_REQUIRE_UV3", "_ADD_PRECOMPUTED_VELOCITY",
        "_NORMALMAP_TANGENT_SPACE1", "_REFRACTION_PLANE", "_REFRACTION_SPHERE", "_REFRACTION_THIN", "_LAYER_MASK_VERTEX_COLOR_MUL", "_LAYER_MASK_VERTEX_COLOR_ADD"
    };

    private enum Kind { Solid, Holes, Clear }

    /// <summary>The loaded HDRP/Lit material of the game that comes closest to a plain wall, one with holes, or glass.</summary>
    private static Material Template(Kind kind)
    {
        bool holes = kind == Kind.Holes, clear = kind == Kind.Clear;
        Material best = null;
        string bestName = null, bestFeatures = null;
        int bestScore = 0;
        foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>()))
        {
            try
            {
                var m = obj?.TryCast<Material>();
                if (!Util.Alive(m) || (m.hideFlags & HideFlags.DontSave) != 0) continue;
                var sh = m.shader;
                if (!Util.Alive(sh) || sh.name != "HDRP/Lit" || m.renderQueue >= 2500 != clear) continue;
                var kw = new HashSet<string>(StringComparer.Ordinal);
                var list = m.shaderKeywords;
                if (list is not null)
                    foreach (var k in list)
                        if (!string.IsNullOrEmpty(k)) kw.Add(k);
                if (Unwanted.Any(kw.Contains) || kw.Contains("_SURFACE_TYPE_TRANSPARENT") != clear) continue;
                // Plain see-through ones only: not those that glow (added to what's behind them).
                if (clear && (!m.HasProperty("_BlendMode") || m.GetFloat("_BlendMode") != 0f)) continue;
                bool normal = kw.Contains("_NORMALMAP"), tangent = kw.Contains("_NORMALMAP_TANGENT_SPACE");
                if (normal && !tangent) continue;
                if (m.HasProperty("_MaterialID") && Math.Abs(m.GetFloat("_MaterialID") - 1f) > 0.01f) continue;
                int score = (kw.Contains("_MASKMAP") ? 20 : 0) + (normal ? 20 : 0) + (tangent ? 10 : 0)
                            + (kw.Contains("_ALPHATEST_ON") == holes ? 25 : -2)
                            + (!clear && kw.Contains("_DISABLE_DECALS") ? -4 : 0) // no bullet holes on it
                            + (kw.Contains("_DOUBLESIDED_ON") ? -1 : 3) + (kw.Contains("_EMISSIVE_COLOR_MAP") ? -1 : 3);
                if (score <= 0 || score < bestScore) continue;
                string name = m.name ?? "";
                if (score == bestScore && best is not null && string.CompareOrdinal(name, bestName) >= 0) continue;
                best = m;
                bestScore = score;
                bestName = name;
                bestFeatures = string.Join(" ", kw.OrderBy(k => k, StringComparer.Ordinal));
            }
            catch { }
        }
        if (best is null) Plugin.L.LogWarning(clear ? "No see-through material of the game's to copy is loaded: water and glass won't be see-through." : "No HDRP/Lit material of the game's to copy is loaded: the map's walls stay unseen.");
        else Plugin.L.LogInfo($"Map materials{(holes ? " with holes" : clear ? " for water and glass" : "")} are copies of the game's '{bestName}' ({bestFeatures}).");
        return best;
    }

    private static Texture2D Plain(Color32 c, string name)
    {
        var t = Made.Add(new Texture2D(4, 4, TextureFormat.RGBA32, true, true) { name = name, hideFlags = HideFlags.DontSave });
        var px = new Il2CppStructArray<Color32>(16);
        for (int i = 0; i < 16; i++) px[i] = c;
        t.SetPixels32(px);
        t.Apply(true, false);
        return t;
    }

    private Texture2D _checks;

    /// <summary>Stands in for a texture that isn't there: checks, 64 pixels wide like the editors' own.</summary>
    private Texture2D Checks()
    {
        if (_checks is not null) return _checks;
        const int n = 64;
        _checks = Made.Add(new Texture2D(n, n, TextureFormat.RGBA32, true, false) { name = "Map missing texture", hideFlags = HideFlags.DontSave });
        var px = new Il2CppStructArray<Color32>(n * n);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                px[y * n + x] = (x / 16 + y / 16) % 2 == 0 ? new Color32(150, 60, 150, 255) : new Color32(40, 40, 40, 255);
        _checks.SetPixels32(px);
        _checks.Apply(true, false);
        _checks.wrapMode = TextureWrapMode.Repeat;
        return _checks;
    }
}
