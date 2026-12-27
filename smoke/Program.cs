// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Globalization;
using MapSynth;

internal static class Program
{
    private static uint Digest(uint hash, byte[] rgba, int count)
    {
        if (rgba.Length != count * 4) throw new InvalidOperationException();
        foreach (byte b in rgba) hash = unchecked((hash ^ b) * 16777619u);
        return hash;
    }

    private static Material Compose(int size)
    {
        var p = new BarkPreset { Knots = 4, Moss = .6f, Shards = 2 };
        p.Finish.Grit = .08f;
        var ground = (GroundPreset)Synth.GetPreset("mud_leaves");
        ground.Density = .5f;
        var mask = Noise.Fbm(size, 4, 6, 4, .65f, 17).Normalized().Blur(2);
        return Synth.Blend(p.Grow(size, 11), ground.Grow(size, 12), mask);
    }

    private static uint Run(string name)
    {
        const int size = 79, count = size * size;
        Material m = name == "blend" ? Compose(size) : Synth.Grow(name, size, ulong.MaxValue);
        if (m.Size != size || m.SizeMeters <= 0 || m.Albedo.Length != 3 * count ||
            m.Height.Length != count || m.Roughness.Length != count)
            throw new InvalidOperationException();
        uint hash = Digest(2166136261u, m.GetAlbedoRgba8(), count);
        hash = Digest(hash, m.GetNormalRgba8(), count);
        hash = Digest(hash, m.GetRoughnessRgba8(), count);
        return Digest(hash, m.GetHeightRgba8(), count);
    }

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        var rng = new Rng(0);
        if (rng.NextUInt64() != 7960286522194355700UL || Rng.Hash2(-2147483647, 2147483647, 0) != 2140100505u)
            return 1;

        var field = new Field(3);
        field.Set(-1, -4, 7);
        if (field.At(2, 2) != 7 || field.At(int.MinValue, -1) != 0 || field.Sample(-.5f, -.5f) != 1.75f)
            return 3;
        if (new Field(1, 4).Blur(12, 2).At(0, 0) != 4 || new Material(2, 1).AmbientOcclusion().At(1, 1) != 1)
            return 4;

        bool benchmark = args.Length > 0 && args[0] == "bench";
        string[] names = { "bark", "rock_face", "forest_floor", "mud_leaves", "blend" };
        foreach (string name in names)
        {
            if (benchmark)
            {
                if (name == "blend") continue;
                Synth.Grow(name, 256, 42);
                for (int i = 0; i < 5; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Material material = Synth.Grow(name, 256, 42);
                    long elapsed = Stopwatch.GetTimestamp() - start;
                    GC.KeepAlive(material);
                    Console.WriteLine(name + " " + (elapsed * 1000.0 / Stopwatch.Frequency).ToString("F3"));
                }
            }
            else
            {
                uint digest = Run(name);
                if (digest == 0 || digest != Run(name)) return 2;
                Console.WriteLine(name + " " + digest.ToString());
            }
        }
        return 0;
    }
}
