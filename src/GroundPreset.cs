// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;

namespace MapSynth;

public sealed class GroundPreset : Preset
{
    internal enum Kind { Crumb, Pebble, Straw, Twig, Tuft, Ellipse, Lobed, Palmate, Trefoil, Rosette }

    internal readonly struct Fall
    {
        internal readonly Kind Kind;
        internal readonly float PerM2, MinSize, MaxSize, MinAge, MaxAge, Clump, ClumpMeters;
        internal readonly Rgb Fresh, Dry;

        internal Fall(Kind kind, float perM2, float minSize, float maxSize, float minAge, float maxAge,
            float clump, float clumpMeters, Rgb fresh, Rgb dry)
        {
            Kind = kind;
            PerM2 = perM2;
            MinSize = minSize;
            MaxSize = maxSize;
            MinAge = minAge;
            MaxAge = maxAge;
            Clump = clump;
            ClumpMeters = clumpMeters;
            Fresh = fresh;
            Dry = dry;
        }
    }

    public float Density { get; set; } = 1;
    public float BedRelief { get; set; }
    public float SoilRoughness { get; set; }
    public Rgb Soil { get; set; }
    public Rgb DampSoil { get; set; }
    internal readonly Fall[] Falls;

    private GroundPreset(string name, float relief, float roughness, Rgb soil, Rgb damp, Fall[] falls)
        : base(name, name == "forest_floor" || name == "mud_leaves")
    {
        BedRelief = relief;
        SoilRoughness = roughness;
        Soil = soil;
        DampSoil = damp;
        Falls = falls;
    }

    internal override Material Generate(int size, ulong seed)
    {
        Check(Density, 0, 4, nameof(Density));
        Check(BedRelief, .00001f, 1, nameof(BedRelief));
        Check(SoilRoughness, .25f, 1, nameof(SoilRoughness));
        return Ground.Grow(this, size, seed);
    }

    // Order is part of the seed contract, including non-clumped layers.
    internal static GroundPreset Create(string name) => name switch
    {
        "forest_floor" => new GroundPreset(name, 0.012f, 0.95f,
            new Rgb(0.20f, 0.15f, 0.09f), new Rgb(0.14f, 0.11f, 0.07f), ForestFloorLayers),
        "mud_leaves" => new GroundPreset(name, 0.008f, 0.8f,
            new Rgb(0.17f, 0.09f, 0.042f), new Rgb(0.092f, 0.059f, 0.026f), MudLeavesLayers),
        "gravel" => new GroundPreset(name, 0.006f, 0.9f,
            new Rgb(0.16f, 0.14f, 0.11f), new Rgb(0.10f, 0.09f, 0.07f), GravelLayers),
        "grass" => new GroundPreset(name, 0.008f, 0.95f,
            new Rgb(0.14f, 0.11f, 0.07f), new Rgb(0.09f, 0.07f, 0.045f), GrassLayers),
        "sand" => new GroundPreset(name, 0.01f, 0.95f,
            new Rgb(0.40f, 0.33f, 0.24f), new Rgb(0.30f, 0.25f, 0.18f), SandLayers),
        "leaves" => new GroundPreset(name, 0.01f, 0.9f,
            new Rgb(0.10f, 0.07f, 0.045f), new Rgb(0.06f, 0.045f, 0.03f), LeavesLayers),
        _ => throw new ArgumentException(nameof(name))
    };

    // Descriptors are immutable and private to the generator. Settings remain per call.
    private static readonly Fall[] ForestFloorLayers =
    {
        new(Kind.Crumb, 9000.0f, 0.002f, 0.005f, 0.8f, 1.0f, 0.0f, 0.2f, new Rgb(0.20f, 0.15f, 0.09f), new Rgb(0.20f, 0.15f, 0.09f)),
        new(Kind.Ellipse, 5500.0f, 0.008f, 0.025f, 0.3f, 0.7f, 0.3f, 0.5f, new Rgb(0.36f, 0.26f, 0.16f), new Rgb(0.28f, 0.21f, 0.12f)),
        new(Kind.Straw, 2500.0f, 0.015f, 0.05f, 0.3f, 0.6f, 0.0f, 0.2f, new Rgb(0.41f, 0.30f, 0.19f), new Rgb(0.40f, 0.31f, 0.19f)),
        new(Kind.Tuft, 2800.0f, 0.012f, 0.035f, 0.0f, 0.2f, 0.6f, 0.4f, new Rgb(0.17f, 0.26f, 0.05f), new Rgb(0.33f, 0.26f, 0.14f)),
        new(Kind.Twig, 90.0f, 0.04f, 0.16f, 0.2f, 0.5f, 0.0f, 0.2f, new Rgb(0.19f, 0.15f, 0.11f), new Rgb(0.15f, 0.12f, 0.09f)),
        new(Kind.Twig, 40.0f, 0.03f, 0.10f, 0.2f, 0.5f, 0.0f, 0.2f, new Rgb(0.19f, 0.15f, 0.11f), new Rgb(0.15f, 0.12f, 0.09f)),
        new(Kind.Pebble, 30.0f, 0.003f, 0.008f, 0.0f, 0.0f, 0.0f, 0.2f, new Rgb(0.52f, 0.40f, 0.27f), new Rgb(0.52f, 0.40f, 0.27f)),
    };

    private static readonly Fall[] MudLeavesLayers =
    {
        new(Kind.Crumb, 6000.0f, 0.002f, 0.006f, 0.9f, 1.0f, 0.0f, 0.2f, new Rgb(0.18f, 0.10f, 0.046f), new Rgb(0.18f, 0.10f, 0.046f)),
        new(Kind.Pebble, 400.0f, 0.002f, 0.008f, 0.0f, 0.0f, 0.0f, 0.2f, new Rgb(0.25f, 0.15f, 0.08f), new Rgb(0.25f, 0.15f, 0.08f)),
        new(Kind.Straw, 250.0f, 0.02f, 0.06f, 0.4f, 0.8f, 0.0f, 0.2f, new Rgb(0.17f, 0.12f, 0.06f), new Rgb(0.14f, 0.09f, 0.05f)),
        new(Kind.Ellipse, 120.0f, 0.015f, 0.035f, 0.6f, 1.0f, 0.0f, 0.3f, new Rgb(0.16f, 0.10f, 0.045f), new Rgb(0.14f, 0.09f, 0.04f)),
        new(Kind.Rosette, 1100.0f, 0.014f, 0.026f, 0.0f, 0.15f, 0.9f, 0.5f, new Rgb(0.16f, 0.19f, 0.035f), new Rgb(0.27f, 0.23f, 0.054f)),
        new(Kind.Rosette, 500.0f, 0.012f, 0.022f, 0.0f, 0.3f, 0.85f, 0.3f, new Rgb(0.24f, 0.25f, 0.045f), new Rgb(0.27f, 0.23f, 0.054f)),
        new(Kind.Tuft, 300.0f, 0.01f, 0.025f, 0.0f, 0.2f, 0.8f, 0.45f, new Rgb(0.12f, 0.13f, 0.03f), new Rgb(0.20f, 0.17f, 0.06f)),
    };

    private static readonly Fall[] GravelLayers =
    {
        new(Kind.Crumb, 20000.0f, 0.001f, 0.003f, 0.9f, 1.0f, 0.0f, 0.2f, new Rgb(0.18f, 0.16f, 0.13f), new Rgb(0.18f, 0.16f, 0.13f)),
        new(Kind.Pebble, 2500.0f, 0.006f, 0.018f, 0.0f, 0.0f, 0.0f, 0.2f, new Rgb(0.30f, 0.27f, 0.23f), new Rgb(0.30f, 0.27f, 0.23f)),
        new(Kind.Pebble, 500.0f, 0.015f, 0.04f, 0.0f, 0.0f, 0.2f, 0.4f, new Rgb(0.22f, 0.20f, 0.17f), new Rgb(0.22f, 0.20f, 0.17f)),
        new(Kind.Ellipse, 40.0f, 0.015f, 0.04f, 0.4f, 0.8f, 0.5f, 0.4f, new Rgb(0.30f, 0.20f, 0.10f), new Rgb(0.22f, 0.15f, 0.08f)),
    };

    private static readonly Fall[] GrassLayers =
    {
        new(Kind.Crumb, 5000.0f, 0.002f, 0.005f, 0.8f, 1.0f, 0.0f, 0.2f, new Rgb(0.14f, 0.11f, 0.07f), new Rgb(0.14f, 0.11f, 0.07f)),
        new(Kind.Straw, 4000.0f, 0.03f, 0.08f, 0.4f, 0.8f, 0.2f, 0.4f, new Rgb(0.35f, 0.30f, 0.17f), new Rgb(0.32f, 0.27f, 0.16f)),
        new(Kind.Tuft, 8000.0f, 0.02f, 0.06f, 0.0f, 0.25f, 0.3f, 0.3f, new Rgb(0.10f, 0.20f, 0.04f), new Rgb(0.30f, 0.26f, 0.13f)),
        new(Kind.Trefoil, 400.0f, 0.01f, 0.02f, 0.0f, 0.2f, 0.7f, 0.3f, new Rgb(0.10f, 0.18f, 0.04f), new Rgb(0.25f, 0.22f, 0.1f)),
    };

    private static readonly Fall[] SandLayers =
    {
        new(Kind.Crumb, 40000.0f, 0.0008f, 0.002f, 0.9f, 1.0f, 0.0f, 0.2f, new Rgb(0.42f, 0.35f, 0.26f), new Rgb(0.42f, 0.35f, 0.26f)),
        new(Kind.Pebble, 300.0f, 0.003f, 0.012f, 0.0f, 0.0f, 0.3f, 0.3f, new Rgb(0.35f, 0.30f, 0.24f), new Rgb(0.35f, 0.30f, 0.24f)),
        new(Kind.Straw, 60.0f, 0.02f, 0.05f, 0.5f, 0.9f, 0.0f, 0.2f, new Rgb(0.40f, 0.33f, 0.22f), new Rgb(0.35f, 0.29f, 0.20f)),
    };

    private static readonly Fall[] LeavesLayers =
    {
        new(Kind.Crumb, 4000.0f, 0.002f, 0.005f, 0.8f, 1.0f, 0.0f, 0.2f, new Rgb(0.10f, 0.07f, 0.045f), new Rgb(0.10f, 0.07f, 0.045f)),
        new(Kind.Lobed, 900.0f, 0.05f, 0.10f, 0.4f, 1.0f, 0.2f, 0.5f, new Rgb(0.40f, 0.22f, 0.08f), new Rgb(0.25f, 0.15f, 0.07f)),
        new(Kind.Ellipse, 1600.0f, 0.03f, 0.07f, 0.3f, 0.9f, 0.2f, 0.4f, new Rgb(0.45f, 0.26f, 0.09f), new Rgb(0.28f, 0.17f, 0.08f)),
        new(Kind.Palmate, 500.0f, 0.05f, 0.11f, 0.2f, 0.7f, 0.3f, 0.5f, new Rgb(0.50f, 0.24f, 0.07f), new Rgb(0.30f, 0.16f, 0.07f)),
        new(Kind.Twig, 40.0f, 0.04f, 0.14f, 0.2f, 0.6f, 0.0f, 0.2f, new Rgb(0.16f, 0.12f, 0.08f), new Rgb(0.12f, 0.09f, 0.06f)),
    };
}
