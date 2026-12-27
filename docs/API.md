# MapSynth API

Add a [project reference](../README.md#generate-a-tile) to `MapSynth.csproj` from your .NET 8 app. The assembly and namespace are both `MapSynth`. You can use the library without Godot or Lua.

```csharp
MapSynth.Material m = MapSynth.Synth.Grow("bark", 512, 42UL);
byte[] color = m.GetAlbedoRgba8();
byte[] normal = m.GetNormalRgba8();
byte[] rough = m.GetRoughnessRgba8();
byte[] height = m.GetHeightRgba8();
```

`Synth.Grow(string name, int size, ulong seed)` runs synchronously and returns a new `Material` on each call. Names are case-sensitive. An unknown name throws `ArgumentException`.

- `bark`, `rock_face`, `forest_floor` and `mud_leaves` have built-in calibration for albedo and roughness. Use `Synth.GrowRaw` to skip it.
- `gravel`, `grass`, `sand` and `leaves` have no calibration. For these names, `Synth.Grow` and `Synth.GrowRaw` give the same result.

## Material data

`Material` owns the arrays below. You can edit their contents directly. For pixel `(x, y)`, use `i = y * Size + x` for height and roughness and `3 * i` for the first albedo channel. Rows run from top to bottom.

| Property | Type | Layout |
| --- | --- | --- |
| Size | int | Width and height in pixels |
| SizeMeters | float | Physical tile width in metres |
| Albedo | float[] | Interleaved linear RGB, 3 × Size² |
| Height | float[] | Displacement in metres, Size² |
| Roughness | float[] | Perceptual roughness, Size² |

Each conversion returns a new, tightly packed RGBA8 byte array with alpha set to 255. Only albedo uses sRGB. Normals use OpenGL +Y. Roughness is linear grayscale, and the height preview maps the tile’s own height range to grayscale. Edits to the float arrays affect future conversions. Finish editing before another thread reads the material.

`new Material(size, sizeMeters)` fills all three maps with zeros. A new `Field` starts at the supplied value (zero by default). You can use both from safe C# without pinning arrays or disposing of buffers.

`size` can be any integer from 1 to 8192. The float arrays take 20 bytes per pixel. Each RGBA8 map adds 4 bytes, for a total of 36 bytes per pixel if you keep all four maps. Allow extra memory for temporary buffers during generation.

Floating-point rounding can differ across platforms, which can change where details appear and how pixels are encoded.

## Presets and blending

Each call to `Synth.GetPreset` gives you a fresh preset. Use finite linear RGB values for colours. If a numeric setting is out of range, generation throws `ArgumentOutOfRangeException`. Avoid changing a preset while it’s generating a tile.

```csharp
using MapSynth;

var bark = new BarkPreset { Years = 50, Knots = 6, Moss = .6f, Shards = 2 };
bark.Finish.Grit = .08f;
Material aged = bark.Grow(256, 17UL);

var stone = new RockPreset { Facets = 14, ChipsPerSquareMeter = 650 };
var floor = (GroundPreset)Synth.GetPreset("forest_floor");
floor.Density = .6f;
Field mask = Noise.Fbm(256, 4, 7, 5, .65f, 29u).Normalized().Blur(2, 2);
Material mixed = Synth.Blend(stone.Grow(256, 17UL), floor.Grow(256, 23UL), mask);
var stain = new Finish { PatinaAmplitude = .15f, PatinaCover = .4f,
    PatinaCells = 5, PatinaColor = new Rgb(.08f, .12f, .03f) };
stain.Apply(mixed, 33UL);
```

Bark tiles are 1 m wide. Rock and ground tiles are 2 m wide. `forest_floor` uses the upstream generator’s defaults. The separate fitted preset file of the same name isn’t loaded.

| API | Behaviour |
| --- | --- |
| `Synth.GetPreset(name)` | Returns a new `BarkPreset`, `RockPreset` or `GroundPreset`. Colours use linear `Rgb` values. |
| `p.GrowRaw(size, seed)` | Generates a tile and applies `p.Finish`. `Synth.GrowRaw(name, size, seed)` uses the default neutral finish. |
| `p.Grow(size, seed)` | Applies `p.Calibration` to the raw result if present. Set it to `null` to disable calibration. `Calibration.Shipped(name).Apply(m)` calibrates an existing material in place. |
| `Noise.Fbm(size, cellsX, cellsY, octaves, hurst, seed)` | Generates a periodic signed field with integer cell counts. Use a 32-bit unsigned seed. Larger Hurst exponents reduce high-frequency detail. |
| `new Field(size, value)` | Owns a scalar `Data` array. `At`, `Set` and bilinear `Sample` wrap in texel coordinates. `Blur(radius, passes)`, `Normalized()` and `Cavity(radius)` return new fields. |
| `Synth.Blend(a, b, mask)` | Returns a new tile with the physical width of `a`. Mask values at or below 0 select `a`, values at or above 1 select `b`, and values in between blend the two. Heights blend in metres. |
| `finish.Apply(m, seed)` | Adjusts albedo in place with patches of light and shade, grit and a tint that preserves luminance. Set `PatinaCover` between 0 and 1. Raw colour values can exceed 1. |
| `m.AmbientOcclusion()` | Returns a `Field` of ambient occlusion values. Each pixel samples eight directions, wrapping at the tile edges. |

## Field and preset limits

Field coordinates wrap on both axes, including negative indices. `Sample` requires finite coordinates. `Blur` accepts a radius from 0 to 8192 and at least one pass. The radius can exceed the tile width.

`Noise.Fbm` accepts 1–20 octaves, a Hurst exponent from 0 to 8 and a cell count from 1 to `1 << (30 - octaves)` on each axis.

`Synth.Blend` requires both materials and the mask to have the same pixel dimensions. You can pass the same material twice. The result always has its own arrays.

- `BarkPreset` accepts 1–200 years of growth, 0–20 knots per square metre, moss from 0 to 1 and 0–8 shards per thousand plate pixels. Opening, critical width and mean crack length use texels at a reference width of 1024 pixels. Depth, lift and ridge amplitude use metres.
- `RockPreset` accepts 1–1024 facets per side and 0–20,000 chips per square metre.
- `GroundPreset.Density` scales the object count in each layer by a factor from 0 to 4. Changing one layer’s count can affect where objects appear in later layers.

## Lua integration

MapSynth doesn’t include a Lua runtime. This example assumes your host exposes the C# types and methods under their original names.

```lua
local stone = Synth.GetPreset("rock_face")
stone.ChipsPerSquareMeter = 500
local ground = Synth.GetPreset("mud_leaves")
ground.Density = 0.7
ground.Finish.Grit = 0.12
local w = Noise.Fbm(256, 4, 6, 4, 0.65, 17):Normalized():Blur(2, 1)
local m = Synth.Blend(stone:Grow(256, 11), ground:Grow(256, 12), w)
local pixels = m:GetAlbedoRgba8()
```

Keep `Material`, `Field` and the returned byte arrays as host objects. Pass the buffers directly to the texture uploader. Bind seeds as unsigned integers or convert exact decimal strings in the host if the Lua bridge uses doubles and seeds exceed 53 bits. For AOT builds, use explicit calls from the adapter to retain the members it needs.
