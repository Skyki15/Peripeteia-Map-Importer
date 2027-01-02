using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;

namespace MapImporter;

/// <summary>
/// Map Importer: plays maps made in TrenchBroom (.map) or Hammer (.vmf) and models of whole maps (.glb, .gltf, .fbx) from the Maps folder.
/// Very big maps come in squares (.blocks), loaded around her while she walks.
/// The readers for glTF and FBX in Models\ are Shibsol's, from PeriImporter.
/// </summary>
[BepInPlugin(Guid, Name, Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "community.peripeteia.mapimporter";
    public const string Name = "Map Importer";
    public const string Version = "0.23.0";

    internal static ManualLogSource L;

    public override void Load()
    {
        L = Log;
        ClassInjector.RegisterTypeInIl2Cpp<Runner>();
        Patches.Apply();
        int n = Maps.Find().Count;
        Log.LogInfo($"{Name} {Version} loaded - {n} map{(n == 1 ? "" : "s")} in {Maps.Folder}. Start them with 'Custom maps' in the main menu.");
    }
}
