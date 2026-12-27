// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using Dn2Cpp.Runtime;

namespace MapSynth;

public static class Synth
{
    public static Material Grow(string name, int size, ulong seed) => GetPreset(name).Grow(size, seed);

    public static Material GrowRaw(string name, int size, ulong seed) => GetPreset(name).GrowRaw(size, seed);

    public static Preset GetPreset(string name) => name switch
    {
        "bark" => new BarkPreset(),
        "rock_face" => new RockPreset(),
        "forest_floor" or "mud_leaves" or "gravel" or "grass" or "sand" or "leaves" =>
            GroundPreset.Create(name),
        _ => throw new ArgumentException("Unknown material name.", nameof(name))
    };

    public static unsafe Material Blend(Material a, Material b, Field mask)
    {
        if (a.Size != b.Size || a.Size != mask.Size)
            throw new ArgumentException("All three grids must have the same dimensions.");
        var result = new Material(a.Size, a.SizeMeters, true, true);
        fixed (float* ac = a.Albedo, ah = a.Height, ar = a.Roughness,
            bc = b.Albedo, bh = b.Height, br = b.Roughness, weights = mask.Data,
            rgb = result.Albedo, height = result.Height, rough = result.Roughness)
            Mix(ac, ah, ar, bc, bh, br, weights, rgb, height, rough, mask.Data.Length);
        return result;
    }

    // A material can be blended with itself.
    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private static unsafe void Mix(float* ac, float* ah, float* ar, float* bc, float* bh, float* br,
        float* weights, float* rgb, float* height, float* rough, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float t = Math.Clamp(weights[i], 0f, 1f);
            Rgb.Lerp(Rgb.Read(ac, i), Rgb.Read(bc, i), t).Write(rgb, i);
            height[i] = Noise.Lerp(ah[i], bh[i], t);
            rough[i] = Noise.Lerp(ar[i], br[i], t);
        }
    }
}

public abstract class Preset
{
    public string Name { get; }
    public Finish Finish { get; } = new();
    public Calibration? Calibration { get; set; }

    internal Preset(string name, bool calibrated)
    {
        Name = name;
        if (calibrated) Calibration = MapSynth.Calibration.Shipped(name);
    }

    internal static void Check(float value, float min, float max, string name)
    {
        if (!(value >= min && value <= max)) throw new ArgumentOutOfRangeException(name);
    }

    public Material Grow(int size, ulong seed)
    {
        var material = GrowRaw(size, seed);
        Calibration?.Apply(material);
        return material;
    }

    public Material GrowRaw(int size, ulong seed)
    {
        Field.Count(size);
        var material = Generate(size, seed);
        Finish.Apply(material, seed);
        return material;
    }

    internal abstract Material Generate(int size, ulong seed);
}

public sealed class Finish
{
    public float PatinaAmplitude { get; set; }
    public int PatinaCells { get; set; } = 3;
    public float PatinaCover { get; set; }
    public Rgb PatinaColor { get; set; } = new(.1f, .12f, .05f);
    public float Grit { get; set; }

    public unsafe void Apply(Material m, ulong seed)
    {
        float amplitude = PatinaAmplitude, coverage = PatinaCover, grain = Grit;
        int cells = PatinaCells;
        Preset.Check(amplitude, 0, 4, nameof(PatinaAmplitude));
        Preset.Check(coverage, 0, 1, nameof(PatinaCover));
        Preset.Check(grain, 0, 4, nameof(Grit));
        Preset.Check(cells, 1, 8192, nameof(PatinaCells));
        if (amplitude == 0 && coverage == 0 && grain == 0) return;

        int n = m.Size, fine = Math.Max(8, n / 4);
        uint s = unchecked((uint)seed) ^ 0xF1;
        using var scratch = new Scratch();
        var patina = amplitude > 0 ? new NoiseRows(scratch, n, cells, 4, .6f, s) : default;
        var grit = grain > 0 ? new NoiseRows(scratch, n, fine, 2, .7f, s ^ 9) : default;
        var cover = coverage > 0 ? new NoiseRows(scratch, n, 2 * cells, 4, .65f, s ^ 5) : default;
        fixed (float* rgb = m.Albedo)
            Weather(rgb, n, patina, grit, cover, amplitude, grain, coverage, PatinaColor);
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private static unsafe void Weather(float* rgb, int n, NoiseRows patina, NoiseRows grit,
        NoiseRows cover, float amplitude, float grain, float coverage, Rgb color)
    {
        float tl = MathF.Max(1e-4f, color.Luma);
        for (int y = 0; y < n; y++, rgb += n * 3)
        {
            float* a = amplitude > 0 ? patina.At(y) : null;
            float* g = grain > 0 ? grit.At(y) : null;
            float* mask = coverage > 0 ? cover.At(y) : null;
            for (int x = 0; x < n; x++)
            {
                float k = 1;
                if (a != null) k *= MathF.Exp(amplitude * 1.6f * a[x]);
                if (g != null) k *= MathF.Exp(grain * 1.6f * g[x]);
                var c = Rgb.Read(rgb, x) * k;
                if (mask != null)
                {
                    float w = Noise.Smooth(-.1f, .25f, mask[x] + coverage - .5f);
                    var tint = color * c.Luma;
                    c = Rgb.Lerp(c, new Rgb(tint.R / tl, tint.G / tl, tint.B / tl), w);
                }
                c.Write(rgb, x);
            }
        }
    }
}
