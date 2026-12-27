# MapSynth-CSharp

MapSynth is a .NET 8 library for generating tileable materials in C#. It runs on the CPU and needs no game engine, source images or external packages.

## Generate a tile

From your .NET 8 project directory, add a reference to `MapSynth.csproj`. Adjust the path if you cloned `MapSynth-CSharp` elsewhere.

```sh
dotnet add reference ../MapSynth-CSharp/MapSynth.csproj
```

This example generates a 512 × 512 tile covering 2 m × 2 m of forest floor. Change the seed to get a different patch.

```csharp
using MapSynth;

Material tile = Synth.Grow("forest_floor", size: 512, seed: 42UL);

byte[] albedo = tile.GetAlbedoRgba8();
byte[] normal = tile.GetNormalRgba8();
byte[] roughness = tile.GetRoughnessRgba8();
byte[] heightPreview = tile.GetHeightRgba8();
```

Each conversion returns a new RGBA8 byte array with alpha set to 255. Use sRGB sampling for albedo and linear sampling for the other maps. Normals follow the OpenGL +Y convention. Roughness and height are grayscale.

The height preview scales each tile to its own minimum and maximum. For displacement in metres, read `tile.Height[y * tile.Size + x]` directly.

## Materials

| Name | Tile width | Built-in calibration |
| --- | --- | --- |
| `bark` | 1 m | Yes |
| `rock_face`, `forest_floor`, `mud_leaves` | 2 m | Yes |
| `gravel`, `grass`, `sand`, `leaves` | 2 m | No |

Names are case-sensitive. `Synth.Grow` applies the built-in calibration to albedo and roughness where available. Use `Synth.GrowRaw` to skip it.

The [API guide](docs/API.md) shows how to adjust presets, blend materials and add weathering. [MapSynthLab](https://github.com/takuma-komatsu/MapSynthLab) uses the library in Godot to generate materials from Lua recipes.

## Memory and portability

A `Material` owns three editable float arrays. `Albedo` stores interleaved linear RGB, `Height` stores displacement in metres and `Roughness` stores perceptual roughness. Edits affect the next conversion. You don’t need to pin or dispose of the arrays.

Tiles can be 1 to 8192 pixels per side, including odd sizes. The float arrays use 20 bytes per pixel, plus 4 bytes for each RGBA8 map you keep. Generation also needs temporary memory.

`Synth.Grow` runs synchronously on one thread. You can also compile the library for Windows and WebAssembly with [dn2cpp](https://github.com/takuma-komatsu/dn2cpp).

Floating-point rounding can vary across platforms, so the same seed can produce different pixels. If you need identical textures everywhere, generate them once and save the maps.

## License

MapSynth-CSharp is a modified C# port of [xirtus/Mapsynth](https://github.com/xirtus/Mapsynth), licensed under the [Mozilla Public License 2.0 (MPL-2.0)](LICENSE). See [NOTICE.md](NOTICE.md) for attribution, the source of the calibration data and redistribution terms.
