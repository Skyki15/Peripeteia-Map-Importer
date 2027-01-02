using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace MapImporter;

/// <summary>
/// The map's lamps and sun, in the brightness her camera is set to (fixed at 2 with 1 on top, where a white wall is at
/// its brightest around 2.4 candela per square metre), and a little light from everywhere so nothing is pitch black.
/// </summary>
internal static class Lights
{
    private const int MostShadows = 16;
    private const float SkyWhite = 1.8f; // white in the sky's picture, candela per square metre: measured against the picture

    /// <summary>A lamp that can be switched, or that rides on a lift.</summary>
    private sealed class Lamp
    {
        public Thing Thing;
        public Light Light;
        public string Name; // in a save
    }

    private static readonly List<Lamp> Lamps = new();

    public static void Clear() => Lamps.Clear();

    /// <summary>A button, trigger, talk or the like has called this name: lamps that are on go out, the others go on. Says how many there are.</summary>
    public static int SetOff(string name)
    {
        int n = 0;
        foreach (var l in Lamps)
        {
            if (!Parts.Named(l.Thing, name) || !Util.Alive(l.Light)) continue;
            n++;
            l.Light.enabled = !l.Light.enabled;
        }
        return n;
    }

    public static void Keep(Kept save)
    {
        foreach (var l in Lamps)
            if (Util.Alive(l.Light) && l.Thing.Text("targetname").Length > 0) save.Lamps[l.Name] = l.Light.enabled;
    }

    /// <summary>Hangs the lamps with a lift's name in "lift" into that lift.</summary>
    public static int Ride(Func<string, Transform> lift)
    {
        int n = 0;
        foreach (var l in Lamps)
        {
            if (lift(l.Thing.Text("lift")) is not { } to) continue;
            l.Light.transform.SetParent(to, false);
            l.Light.transform.localPosition = l.Thing.At;
            n++;
        }
        return n;
    }

    public static void Build(Level level, Transform root)
    {
        RenderSettings.fog = false;

        var lamps = level.Things.Where(t => t.Is("light")).OrderByDescending(t => t.Num("light", 300f)).ToList();
        var names = Kept.Names(lamps, t => (t.Class, t.At.x, t.At.y, t.At.z));
        int shadows = 0, off = 0;
        foreach (var t in lamps)
        {
            // "light" is how far it reaches, in map units, as in Quake. At that distance one lux is left.
            float reach = Mathf.Max(0.5f, t.Num("light", 300f) / (float)World.UnitsPerMetre);
            bool casts = t.On("shadows", true) && shadows < MostShadows;
            if (casts) shadows++;
            var (l, hd) = Make("light", LightType.Point, root, t.Tint("_color"), casts);
            l.transform.position = t.At;
            hd.SetRange(reach * 1.5f);
            hd.SetIntensity(reach * reach, LightUnit.Candela);
            if (t.Text("targetname").Length + t.Text("lift").Length == 0) continue;
            Lamps.Add(new Lamp { Thing = t, Light = l, Name = names[t] });
            bool on = Saves.Kept is { } save && save.Lamps.TryGetValue(names[t], out bool was) ? was : t.On("start", true);
            l.enabled = on;
            if (!on) off++;
        }

        var sun = level.Things.FirstOrDefault(t => t.Is("light_sun"));
        Light sunLight = null;
        if (sun is not null)
        {
            var (l, hd) = Make("sun", LightType.Directional, root, sun.Tint("_color"), true);
            l.transform.rotation = Quaternion.Euler(Mathf.Clamp(sun.Num("height", 50f), 5f, 90f), sun.Yaw, 0f);
            hd.SetIntensity(12f * sun.Num("light", 100f) / 100f, LightUnit.Lux);
            sunLight = l;
        }
        // The game asks this one whether the sun shows her to enemies; the arena's own is switched off.
        foreach (var c in Object.FindObjectsOfType<LightController>()) c.directionalLight = sunLight;

        Cubemap own = null;
        Util.Try("The map's own sky", () => own = OwnSky(level));
        Util.Try("The sky", () => Sky(root, sun is not null, own, level.World));

        float fill = level.World.Num("ambient", lamps.Count == 0 && sun is null ? 60f : 12f);
        if (fill > 0f)
        {
            float lux = fill * 0.2f;
            Fill(root, new Vector3(0f, -1f, 0f), lux);
            Fill(root, new Vector3(0f, 1f, 0f), lux * 0.5f);
            Fill(root, new Vector3(1f, -0.3f, 0.5f), lux * 0.7f);
            Fill(root, new Vector3(-1f, -0.3f, -0.5f), lux * 0.6f);
        }
        Plugin.L.LogInfo($"Light: {lamps.Count} lamps ({shadows} with shadows, {off} switched off), {(sun is null ? "no sun" : "a sun")}, {fill:0.#} from everywhere.");
    }

    private static (Light, HDAdditionalLightData) Make(string name, LightType type, Transform root, Color tint, bool shadows)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        var l = go.AddComponent<Light>();
        l.type = type;
        l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
        l.color = tint;
        var hd = go.AddComponent<HDAdditionalLightData>();
        hd.EnableShadows(shadows);
        return (l, hd);
    }

    /// <summary>Faint light from one side, without shadow, shine or beams in the fog.</summary>
    private static void Fill(Transform root, Vector3 dir, float lux)
    {
        var (l, hd) = Make("fill", LightType.Directional, root, Color.white, false);
        l.transform.rotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up);
        hd.SetIntensity(lux, LightUnit.Lux);
        hd.affectSpecular = false;
        hd.affectsVolumetric = false;
    }

    /// <summary>
    /// Her camera brings the look of the arena along. Its brightness stays as it is, the rest is overruled here: no fog, the
    /// sky (a red dusk, a thousand times too bright for the open) turned down until it can be seen, and no light from it on
    /// anything: its glow on the walls was stronger than their textures. The map has its own light instead.
    /// </summary>
    private static void Sky(Transform root, bool sun, Cubemap own, Thing world)
    {
        int layer = -1;
        foreach (var v in Object.FindObjectsOfType<Volume>())
            if (Util.Alive(v) && v.isGlobal && Util.Alive(v.sharedProfile) && Has(v.sharedProfile, "HDRISky")) layer = v.gameObject.layer;
        if (layer < 0)
        {
            layer = 8;
            Plugin.L.LogWarning("The look her camera brings along wasn't found: sky and brightness may be off.");
        }

        var profile = Made.Add(ScriptableObject.CreateInstance<VolumeProfile>());
        profile.hideFlags = HideFlags.DontSave;
        Part<Fog>(profile, c =>
        {
            c.enabled.overrideState = true;
            c.enabled.value = false;
        });
        HDRISky sky = null;
        Part<HDRISky>(profile, c =>
        {
            c.multiplier.overrideState = true;
            c.multiplier.value = sun ? 25f : 8f;
            if (own is null) return;
            sky = c;
            c.hdriSky.overrideState = true;
            c.hdriSky.value = own;
            c.rotation.overrideState = true;
            c.rotation.value = 0f;
            c.multiplier.value = SkyWhite * Mathf.Clamp(world.Num("sky_light", 100f), 0f, 10000f) / 100f;
        });
        if (sky is not null)
        {
            // Only the picture: no clouds of the level's over it, nothing that drifts or bends it.
            Part<VisualEnvironment>(profile, c =>
            {
                c.cloudType.overrideState = true;
                c.cloudType.value = 0;
            });
            Util.Try("Keeping the sky still", () =>
            {
                sky.enableBackplate.overrideState = true;
                sky.enableBackplate.value = false;
                sky.distortionMode.overrideState = true;
                sky.distortionMode.value = HDRISky.DistortionMode.None;
            });
        }
        Part<IndirectLightingController>(profile, c =>
        {
            c.indirectDiffuseLightingMultiplier.overrideState = true;
            c.indirectDiffuseLightingMultiplier.value = 0f;
            c.reflectionLightingMultiplier.overrideState = true;
            c.reflectionLightingMultiplier.value = 0f;
        });

        var go = new GameObject("look") { layer = layer };
        go.transform.SetParent(root, false);
        var look = go.AddComponent<Volume>();
        look.isGlobal = true;
        look.priority = 500f;
        look.weight = 1f;
        look.sharedProfile = profile;
    }

    /// <summary>The look with her eyes under water, switched off to begin with: darker, and green and blue are what's left.</summary>
    public static Volume Under(Transform root)
    {
        int layer = 8;
        foreach (var v in Object.FindObjectsOfType<Volume>())
            if (Util.Alive(v) && v.isGlobal && v.priority == 500f) layer = v.gameObject.layer;
        var profile = Made.Add(ScriptableObject.CreateInstance<VolumeProfile>());
        profile.hideFlags = HideFlags.DontSave;
        Part<ColorAdjustments>(profile, c =>
        {
            c.colorFilter.overrideState = true;
            c.colorFilter.value = new Color(0.35f, 0.75f, 0.8f, 1f);
            c.contrast.overrideState = true;
            c.contrast.value = -20f;
        });
        var go = new GameObject("under water") { layer = layer };
        go.transform.SetParent(root, false);
        var look = go.AddComponent<Volume>();
        look.isGlobal = true;
        look.priority = 510f;
        look.weight = 0f;
        look.sharedProfile = profile;
        return look;
    }

    /// <summary>
    /// The map's own sky, or null: a picture (see SkyPicture), named by "sky" of the map itself, or lying next to the map with the
    /// map's name and ".sky" ("My Room.sky.jpg"), which works for every kind of map.
    /// </summary>
    private static unsafe Cubemap OwnSky(Level level)
    {
        string wanted = level.World.Text("sky"), file = Maps.Sky(level.Entry, wanted);
        if (file is null)
        {
            if (wanted.Length > 0) Plugin.L.LogWarning($"The sky '{wanted}' wasn't found. It belongs next to the map, as PNG or JPG.");
            return null;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.DontSave };
        try
        {
            if (!ImageConversion.LoadImage(t, File.ReadAllBytes(file), false) || t.width < 16 || t.height < 8)
            {
                Plugin.L.LogWarning($"The sky '{Path.GetFileName(file)}' can't be read. It has to be a PNG or JPG, and at most {SystemInfo.maxTextureSize} pixels wide and high.");
                return null;
            }
            int w = t.width, h = t.height;
            var from = t.GetPixels32();
            // The content of the game's arrays starts behind a head of four pointers.
            var pixels = (byte*)from.Pointer + 4 * IntPtr.Size;
            var how = SkyPicture.Of(pixels, w, h);
            int n = SkyPicture.Side(w, how);
            if (how == SkyPicture.Panorama && Math.Abs(w - 2 * h) > w / 50)
                Plugin.L.LogWarning($"The sky '{Path.GetFileName(file)}' is {w} x {h}: a panorama is twice as wide as high, and the six sides of a cube are six squares. This one will look stretched.");
            var to = new Il2CppStructArray<Color>((long)n * n);
            // The short way to make a cube (with a TextureFormat) takes the picture's colours for amounts of light: far too pale.
            var cube = Made.Add(new Cubemap(n, GraphicsFormat.R8G8B8A8_SRGB, TextureCreationFlags.MipChain) { name = "Map sky", hideFlags = HideFlags.DontSave });
            float turn = level.World.Num("sky_turn", 0f);
            for (int side = 0; side < 6; side++)
            {
                SkyPicture.Fill(side, n, pixels, w, h, how, turn, (float*)((byte*)to.Pointer + 4 * IntPtr.Size));
                cube.SetPixels(to, (CubemapFace)side);
            }
            cube.filterMode = FilterMode.Trilinear;
            cube.Apply(true, true);
            Plugin.L.LogInfo($"Sky: {Path.GetFileName(file)}, {w} x {h}, {how.Name}, turned {turn:0.#}, as {cube.graphicsFormat}, in {watch.ElapsedMilliseconds} ms.");
            return cube;
        }
        finally { Object.Destroy(t); }
    }

    /// <summary>Only what is set here overrules the level's: the rest of the part (the sky's picture) stays the level's own.</summary>
    private static void Part<T>(VolumeProfile profile, Action<T> set) where T : VolumeComponent
        => Util.Try("The look, " + typeof(T).Name, () =>
        {
            var c = profile.Add(Il2CppType.Of<T>(), false)?.TryCast<T>() ?? throw new InvalidOperationException("the game didn't make it");
            c.hideFlags = HideFlags.DontSave;
            Made.Add(c);
            c.active = true;
            set(c);
        });

    private static bool Has(VolumeProfile p, string component)
    {
        for (int i = 0; i < p.components.Count; i++)
            if (Util.Alive(p.components[i]) && p.components[i].GetIl2CppType().Name == component) return true;
        return false;
    }

    /// <summary>What the picture is really drawn with, for the log: the settings of every zone and camera put together.</summary>
    public static string Report()
    {
        var cam = Camera.main;
        if (!Util.Alive(cam)) return "no main camera";
        var stack = HDCamera.GetOrCreate(cam, 0).volumeStack;
        if (stack is null) return "nothing known";
        var e = stack.GetComponent(Il2CppType.Of<Exposure>())?.TryCast<Exposure>();
        var s = stack.GetComponent(Il2CppType.Of<HDRISky>())?.TryCast<HDRISky>();
        var f = stack.GetComponent(Il2CppType.Of<Fog>())?.TryCast<Fog>();
        var g = stack.GetComponent(Il2CppType.Of<IndirectLightingController>())?.TryCast<IndirectLightingController>();
        return $"camera '{cam.name}', brightness {(e is null ? "?" : $"{e.mode.value} {e.fixedExposure.value:0.##} {e.compensation.value:+0.##;-0.##;0}")}, sky {(s is null ? "?" : s.multiplier.value.ToString("0.##"))}, fog {(f is null ? "?" : f.enabled.value ? "on" : "off")}, light from the sky {(g is null ? "?" : $"{g.indirectDiffuseLightingMultiplier.value:0.##}/{g.reflectionLightingMultiplier.value:0.##}")}";
    }
}
