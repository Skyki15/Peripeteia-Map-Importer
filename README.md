# Map Importer

BepInEx mod for the game Peripeteia. Play your own maps, made in TrenchBroom, Hammer++ or Blender.

See [README.txt](README.txt) for the full guide, settings and changelog.

Still in testing. A temporary helper until the game's own level importer is out.

## Credits

The readers for .glb, .gltf and .fbx in the folder `Models` come from [PeriImporter](https://github.com/Shibsol/PeriImporter) by Shibsol, used with their permission. They are **not** covered by the MIT license.

MP3 files are read with [NLayer](https://github.com/naudio/NLayer) by Mark Heath, Andrew Ward and contributors (MIT license, see `NLayer-LICENSE.txt`); the build gets it from NuGet.

## Install

Requires BepInEx 6 bleeding edge build 793 (`BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793+dbc82f0.zip` from https://builds.bepinex.dev/projects/bepinex_be). BepInEx 5 and the Mono versions don't work: the game is IL2CPP.

Put `MapImporter.dll`, `NLayer.dll` and the folders `Maps`, `TrenchBroom` and `Hammer` into `Peripeteia\BepInEx\plugins\MapImporter\`.

## Building

```
dotnet build -c Release -p:GameDir="C:\path\to\Peripeteia"
```

The game folder must have BepInEx installed and started once (for the `BepInEx\interop` assemblies). The build copies the mod into `BepInEx\plugins\MapImporter`.

## License

MIT (the code; for the rest see Credits)
