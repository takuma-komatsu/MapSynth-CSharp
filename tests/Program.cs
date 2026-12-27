// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using MapSynth;

internal static class Program
{
    private static readonly string[] Names = { "bark", "rock_face", "forest_floor", "mud_leaves" };
    private static int failures;

    private static void Check(bool condition, string message)
    {
        if (condition) return;
        failures++;
        Console.Error.WriteLine(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new Exception("Invalid input accepted");
    }

    private static void Basics()
    {
        Reject(() => Synth.Grow("Bark", 32, 0));
        Reject(() => Synth.Grow("bark", int.MaxValue, 0));
        Reject(() => Synth.Grow("rock_face", 0, 0));
        Reject(() => new Field(-1));
        Reject(() => new Field(1).Blur(-1));
        Reject(() => new Field(8193));
        Reject(() => new Field(3).Blur(8193));
        Reject(() => new Field(3).Blur(1, 0));
        Reject(() => new Field(3).Sample(float.PositiveInfinity, 0));
        Reject(() => new Material(3, float.NaN));
        Reject(() => Noise.Worley(float.NaN, 1, 2, 2, 1, 1, 1, 0));
        Reject(() => new RockPreset { Facets = 0 }.Grow(8, 0));
        Reject(() => Noise.Fbm(32, 1, 0, 4, .5f, 0));
        var f = new Field(3);
        f.Set(-1, -4, 7);
        Check(f.At(2, 2) == 7 && f.At(int.MinValue, -1) == 0 && f.Sample(-.5f, -.5f) == 1.75f, "Field wrap");
        Check(new Field(1, 4).Blur(12, 2).Data[0] == 4, "Wide blur");
        var span = new Field(3);
        span.Data[0] = -0f;
        span.Data[5] = 2;
        span.Data[8] = -1;
        var normalized = span.Normalized();
        for (int i = 0; i < span.Data.Length; i++)
            Check(normalized.Data[i] == (span.Data[i] + 1) * (1f / 3), "Normalized tail");
        span.Data[4] = float.NaN;
        Check(span.Normalized().Data.All(float.IsNaN), "Normalized NaN propagation");
        Check(new Field(3, 7).Normalized().Data.All(x => x == 0), "Constant field");
        var a = new Material(3, 1);
        var b = new Material(3, 2);
        b.Albedo[0] = 1;
        b.Height[3] = 1;
        b.Roughness[2] = 1;
        var c = Synth.Blend(a, b, new Field(3, .25f));
        Check(c.Albedo[0] == .25f && c.Height[3] == .25f && c.Roughness[2] == .25f && a.Albedo[0] == 0, "Blend");
        Check(a.GetHeightRgba8()[0] == 0 && b.GetNormalRgba8()[1] > 128, "Flat height or +Y normal");
        Check(Synth.Blend(b, b, new Field(3, .25f)).Albedo.SequenceEqual(b.Albedo), "Shared blend input");
        Reject(() => Synth.Blend(a, b, new Field(1)));
        foreach (string name in Names)
        {
            var tiny = Synth.Grow(name, 1, 0);
            Check(tiny.Height.All(float.IsFinite) && tiny.Albedo.All(float.IsFinite) &&
                tiny.Roughness.All(float.IsFinite) && tiny.GetNormalRgba8().SequenceEqual(new byte[] { 128, 128, 255, 255 }),
                "Single pixel " + name);
        }
        var raw = Synth.GrowRaw("bark", 37, 7);
        Calibration.Shipped("bark").Apply(raw);
        var again = Synth.Grow("bark", 37, 7);
        Check(raw.Height.SequenceEqual(again.Height) && raw.Albedo.SequenceEqual(again.Albedo) &&
            raw.Roughness.SequenceEqual(again.Roughness), "Raw + calibration");
    }

    private static void Kernels()
    {
        // Reference sums must start at the same wrapped sample on each axis.
        var f = Noise.Fbm(7, 3, 19, 6, .65f, 17);
        foreach (int radius in new[] { 0, 1, 7, 15 })
        {
            var tmp = new Field(f.Size);
            var blurred = f.Blur(radius);
            for (int y = 0; y < f.Size; y++)
            for (int x = 0; x < f.Size; x++)
            {
                float sum = 0;
                for (int k = -radius; k <= radius; k++) sum += f.At(x + k, y);
                tmp.Set(x, y, sum / (radius * 2 + 1));
            }
            for (int y = 0; y < f.Size; y++)
            for (int x = 0; x < f.Size; x++)
            {
                float sum = 0;
                for (int k = -radius; k <= radius; k++) sum += tmp.At(x, y + k);
                Check(blurred.At(x, y) == sum / (radius * 2 + 1), "Periodic blur");
            }
        }
        Check(Noise.Fbm(3, 1024, 1, 20, .5f, uint.MaxValue).Data.All(float.IsFinite), "Sparse lattice");
        Check(new RockPreset { Facets = 1024, ChipsPerSquareMeter = 0 }.Grow(17, 42)
            .Height.All(float.IsFinite), "Direct cell search");
        var tile = new Material(129, 1);
        Check(tile.Albedo.All(x => x == 0) && tile.Roughness.All(x => x == 0), "Zeroed public maps");
        for (int i = 0; i < tile.Albedo.Length; i++) tile.Albedo[i] = i / (float)tile.Albedo.Length * 1.2f - .1f;
        var image = tile.GetAlbedoRgba8();
        for (int i = 0; i < tile.Albedo.Length; i++)
        {
            float x = Math.Clamp(tile.Albedo[i], 0f, 1f);
            float v = x <= .0031308f ? 12.92f * x : 1.055f * MathF.Pow(x, 1f / 2.4f) - .055f;
            Check(image[i + i / 3] == (byte)(Math.Clamp(v, 0, 1) * 255f + .5f), "sRGB transfer");
        }
        tile.Albedo[0] = 1;
        Check(tile.GetAlbedoRgba8()[0] == 255 && image[0] == 0, "Editable source and fresh output");
    }

    private static void Vectors(string path)
    {
        ulong? previous = null;
        Rng rng = default;
        float sample = 0;
        int count = 0;
        foreach (string line in File.ReadLines(path))
        {
            string[] t = line.Split(' ');
            ulong seed = ulong.Parse(t[0]);
            uint s = unchecked((uint)seed);
            if (seed != previous)
            {
                rng = new Rng(seed);
                // The first and last period wrap to the same lattice corners.
                sample = Noise.Fbm(8, 7, 7, 5, .6f, s).At(-2, 9);
                previous = seed;
            }
            int x = int.Parse(t[1]);
            var c = Noise.Worley(x / 1e8f, -.875f, 3, 5, 1, 1, .9f, s);
            Check(rng.NextUInt64() == ulong.Parse(t[2]) && Rng.Hash2(x, -x, s) == uint.Parse(t[3])
                && c.Id == uint.Parse(t[4]), "Integer vector " + line);
            Check(Math.Abs(c.F1 - float.Parse(t[5])) < 1e-6 && Math.Abs(sample - float.Parse(t[6])) < 1e-6,
                "Noise vector " + line);
            count++;
        }
        Check(count == 15, "Missing vectors");
        Console.WriteLine($"{count} Rust RNG, hash, cellular and fBm vectors");
    }

    private static Material Generate(string name, int n, ulong seed)
    {
        if (name != "weathered") return Synth.Grow(name, n, seed);
        var p = new BarkPreset { Moss = .8f, Knots = 7, Shards = 3, Ridge = .002f };
        p.Finish.PatinaAmplitude = .15f;
        p.Finish.PatinaCover = .4f;
        p.Finish.Grit = .1f;
        return p.GrowRaw(n, seed);
    }

    private static void Compare(string dir, string output, string name, int n, ulong seed)
    {
        string id = $"{name}-{n}-{seed}";
        var m = Generate(name, n, seed);
        using var input = new BinaryReader(File.OpenRead(Path.Combine(dir, id + ".bin")));
        Check(m.Size == n && input.ReadSingle() == m.SizeMeters && m.Albedo.Length == n * n * 3
            && m.Height.Length == n * n && m.Roughness.Length == n * n, "Layout " + id);
        Console.Write(id);
        foreach (var map in new[] { m.Albedo, m.Height, m.Roughness })
        {
            double max = 0, abs = 0;
            foreach (float v in map)
            {
                double d = Math.Abs(v - input.ReadSingle());
                max = Math.Max(max, d);
                abs += d;
            }
            double mean = abs / map.Length;
            Console.Write($" {max:G4}/{mean:G4}");
            Check(max <= (map == m.Height ? 2e-6 : 2e-5) && mean < 1e-6, "Float error " + id);
        }
        byte[]? sheet = n == 256 ? new byte[n * n * 3 * 8] : null;
        byte[][] images = { m.GetAlbedoRgba8(), m.GetNormalRgba8(), m.GetRoughnessRgba8(), m.GetHeightRgba8() };
        for (int k = 0; k < 4; k++)
        {
            byte[] img = images[k];
            int max = 0, different = 0;
            long sum = 0;
            bool valid = img.Length == n * n * 4;
            for (int i = 0; i < n * n; i++)
            {
                int x = i % n, y = i / n;
                valid &= img[4 * i + 3] == 255;
                byte gray = 0;
                for (int channel = 0; channel < 3; channel++)
                {
                    if (k < 2 || channel == 0) gray = input.ReadByte();
                    byte actual = img[i * 4 + channel];
                    if (k >= 2) valid &= actual == img[i * 4];
                    int d = Math.Abs(actual - gray);
                    max = Math.Max(max, d);
                    if (d != 0) different++;
                    sum += d;
                    if (sheet != null)
                    {
                        int j = (y * n * 4 + k * n + x) * 3 + 2 - channel;
                        sheet[j] = gray;
                        sheet[j + n * n * 12] = actual;
                    }
                }
            }
            Console.Write($" {max}/{different}");
            Check(valid && max <= 1 && (double)sum / (3 * n * n) < .005, "Image error " + id + " " + k);
        }
        Check(input.BaseStream.Position == input.BaseStream.Length, "Trailing data " + id);
        Console.WriteLine();
        if (sheet != null) SaveBmp(Path.Combine(output, name + ".bmp"), sheet, 4 * n, 2 * n);
    }

    // The sheet width is a multiple of four. Negative height gives top-down BGR rows.
    private static void SaveBmp(string path, byte[] pixels, int width, int height)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write((ushort)0x4d42);
        w.Write(54 + pixels.Length);
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(width);
        w.Write(-height);
        w.Write((short)1);
        w.Write((short)24);
        w.Write(0);
        w.Write(pixels.Length);
        w.Write(new byte[16]);
        w.Write(pixels);
    }

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        Basics();
        Kernels();
        Vectors("tests/fixtures/vectors.txt");
        foreach (string name in Names) Compare("tests/fixtures", "", name, 32, 0);
        if (args.Length != 0)
        {
            string output = args.Length > 1 ? args[1] : "artifacts/comparison";
            Directory.CreateDirectory(output);
            Vectors(Path.Combine(args[0], "vectors.txt"));
            Console.WriteLine("case max/MAE RGB H R | max/count RGB normal rough height (8-bit RGB channels)");
            foreach (string name in Names)
            {
                Compare(args[0], output, name, 32, 0);
                Compare(args[0], output, name, 79, ulong.MaxValue);
                Compare(args[0], output, name, 256, 42);
                Compare(args[0], output, name, 512, 7);
                Compare(args[0], output, name, 1024, 0x123456789abcdef0UL);
            }
            foreach (string name in new[] { "gravel", "grass", "sand", "leaves", "weathered" })
                Compare(args[0], output, name, 96, 123);
        }
        Console.WriteLine($"Failures: {failures}");
        return failures == 0 ? 0 : 1;
    }
}
