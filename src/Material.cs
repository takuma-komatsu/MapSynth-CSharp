// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using Dn2Cpp.Runtime;
using System.Runtime.CompilerServices;

namespace MapSynth;

public sealed unsafe class Material
{
    public int Size { get; }
    public float SizeMeters { get; }
    public float[] Albedo { get; }
    public float[] Height { get; }
    public float[] Roughness { get; }
    internal Field Relief { get; }
    internal float Texel => SizeMeters / Size;

    public Material(int size, float sizeMeters) : this(size, sizeMeters, false, false) { }

    // Public construction always zeroes all maps. Internal callers opt in
    // only for planes overwritten in full before any read or publication.
    internal Material(int size, float sizeMeters, bool fillColors, bool fillHeight)
    {
        int count = Field.Count(size);
        if (!(sizeMeters >= 1e-6f && sizeMeters <= 1e6f))
            throw new ArgumentOutOfRangeException(nameof(sizeMeters));
        Size = size;
        SizeMeters = sizeMeters;
        Albedo = fillColors ? GC.AllocateUninitializedArray<float>(3 * count) : new float[3 * count];
        Height = fillHeight ? GC.AllocateUninitializedArray<float>(count) : new float[count];
        Relief = new Field(size, Height);
        Roughness = fillColors ? GC.AllocateUninitializedArray<float>(count) : new float[count];
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Byte(float f) => (byte)(Math.Clamp(f, 0f, 1f) * 255f + .5f);

    private static class SrgbBands
    {
        internal const int Count = 8192;
        internal static readonly byte[] Codes = Build();

        // A band is reusable only if both ends round to the same code,
        // away from the rounding boundary. Evaluate all other samples with
        // the original transfer function on this runtime, including the knee.
        private static byte[] Build()
        {
            var codes = new byte[Count];
            float lo = 0;
            fixed (byte* dst = codes)
            for (int i = 0; i < Count; i++)
            {
                float x = (i + 1) / (float)Count;
                float hi = (1.055f * MathF.Pow(x, 1f / 2.4f) - .055f) * 255f + .5f;
                if (i / (float)Count > .0031308f && (int)(lo - .001f) == (int)(hi + .001f))
                    dst[i] = (byte)lo;
                lo = hi;
            }
            return codes;
        }
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Srgb(float c, byte* codes)
    {
        // Multiplication by 2^13 is exact in this range. Zero is reserved
        // for the direct path (all nonlinear codes are positive).
        if (c >= 0 && c < 1)
        {
            byte code = codes[(int)(c * SrgbBands.Count)];
            if (code != 0) return code;
        }
        c = Math.Clamp(c, 0f, 1f);
        return Byte(c <= .0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1f / 2.4f) - .055f);
    }

    public byte[] GetAlbedoRgba8()
    {
        int count = Height.Length;
        var bytes = GC.AllocateUninitializedArray<byte>(4 * count);
        fixed (byte* dst = bytes, codes = SrgbBands.Codes)
        fixed (float* src = Albedo)
            PackAlbedo(src, dst, count, codes);
        return bytes;
    }

    // Each encoder writes a freshly allocated buffer disjoint from its input.
    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void PackAlbedo(float* src, byte* dst, int count, byte* codes)
    {
        for (int i = 0; i < count; i++, src += 3, dst += 4)
        {
            dst[0] = Srgb(src[0], codes);
            dst[1] = Srgb(src[1], codes);
            dst[2] = Srgb(src[2], codes);
            dst[3] = 255;
        }
    }

    public byte[] GetRoughnessRgba8() => Gray(Roughness, 0, 1);

    public byte[] GetHeightRgba8()
    {
        Relief.Range(out float min, out float max);
        return Gray(Height, min, 1f / MathF.Max(max - min, 1e-12f));
    }

    private static byte[] Gray(float[] channel, float min, float scale)
    {
        var bytes = GC.AllocateUninitializedArray<byte>(4 * channel.Length);
        fixed (byte* dst = bytes)
        fixed (float* src = channel)
            PackGray(src, dst, channel.Length, min, scale);
        return bytes;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void PackGray(float* src, byte* dst, int count, float min, float scale)
    {
        for (int i = 0; i < count; i++, dst += 4)
        {
            byte c = Byte((src[i] - min) * scale);
            dst[0] = dst[1] = dst[2] = c;
            dst[3] = 255;
        }
    }

    public byte[] GetNormalRgba8()
    {
        var bytes = GC.AllocateUninitializedArray<byte>(4 * Height.Length);
        fixed (float* h = Height)
        fixed (byte* dst = bytes)
            PackNormals(h, dst, Size, 2 * Texel);
        return bytes;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void PackNormals(float* h, byte* dst, int n, float step)
    {
        for (int y = 0; y < n; y++)
        {
            float* row = h + y * n;
            float* above = h + (y == 0 ? n - 1 : y - 1) * n;
            float* below = h + (y + 1 == n ? 0 : y + 1) * n;
            for (int x = 0; x < n; x++, dst += 4)
            {
                int l = x == 0 ? n - 1 : x - 1;
                int r = x + 1 == n ? 0 : x + 1;
                float dx = (row[r] - row[l]) / step;
                float dy = (above[x] - below[x]) / step;
                float len = MathF.Sqrt(dx * dx + dy * dy + 1);
                dst[0] = Byte(-dx / len * .5f + .5f);
                dst[1] = Byte(-dy / len * .5f + .5f);
                dst[2] = Byte(1f / len * .5f + .5f);
                dst[3] = 255;
            }
        }
    }

    public Field AmbientOcclusion()
    {
        var result = Field.Uninitialized(Size);
        using var scratch = new Scratch();
        fixed (float* h = Height, dst = result.Data)
            Occlude(scratch, h, dst, null, 0, 0, false, null);
        return result;
    }

    private struct Ray
    {
        internal float* A, B;
        internal float Fraction, Length;
    }

    // Preserve rounding when adding subpixel offsets at different coordinates.
    // Each wrapped column pair addresses [0,n) in both selected height rows.
    internal void Occlude(Scratch scratch, float* heights, float* output, float* rgb, float floor, float strength,
        bool generated, float* work)
    {
        int n = Size;
        // Each generator lends an idle n*n scratch plane. Small planes and
        // the public operation without scratch need a dedicated tap table.
        Tap* columns = work != null && n * n * sizeof(float) >= 24 * n * sizeof(Tap)
            ? (Tap*)work : (Tap*)scratch.Alloc(24 * n, sizeof(Tap));
        Ray* rays = stackalloc Ray[24];
        float* dy = stackalloc float[24];
        int first = 0;
        for (int k = 0; k < 8; k++)
        {
            float angle = k * MathF.Tau / 8f;
            float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            for (int j = 0; j < 3; j++)
            {
                int i = k * 3 + j;
                float radius = j == 0 ? 2 : j == 1 ? 6 : 16;
                float dx = cos * radius;
                dy[i] = sin * radius;
                rays[i].Length = radius * Texel;
                for (int x = 0; x < n; x++)
                {
                    Tap tap = new Tap(x + dx, n);
                    columns[x * 24 + i] = tap;
                    if ((k & 1) == 0 && tap.Fraction != 0) first = Math.Max(first, x + 1);
                }
            }
        }
        for (int y = 0; y < n; y++)
        {
            int split = generated ? first : n;
            for (int j = 0; j < 24; j++)
            {
                Tap t = new Tap(y + dy[j], n);
                rays[j].A = heights + t.A * n;
                rays[j].B = heights + t.B * n;
                rays[j].Fraction = t.Fraction;
                if (j % 6 < 3 && t.Fraction != 0) split = n;
            }
            Horizon(columns, rays, heights, output, rgb, y * n, split, n, floor, strength);
        }
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Slope(Tap* col, Ray* ray, float h)
    {
        float a = Noise.Lerp(ray->A[col->A], ray->A[col->B], col->Fraction);
        float b = Noise.Lerp(ray->B[col->A], ray->B[col->B], col->Fraction);
        return (Noise.Lerp(a, b, ray->Fraction) - h) / ray->Length;
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Angle(float a, float b, float c)
    {
        float best = a > b ? a : b;
        best = c > best ? c : best;
        return best > 0 ? MathF.Atan(best) / (MathF.PI / 2) : 0;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private static void Horizon(Tap* col, Ray* rays, float* heights, float* output, float* rgb,
        int start, int split, int n, float floor, float strength)
    {
        for (int i = start; i < start + n; i++, col += 24)
        {
            float occ = 0, h = heights[i];
            if (i < start + split)
            {
                for (int k = 0; k < 24; k += 3)
                {
                    float best = MathF.Max(0, Slope(col + k, rays + k, h));
                    best = MathF.Max(best, Slope(col + k + 1, rays + k + 1, h));
                    best = MathF.Max(best, Slope(col + k + 2, rays + k + 2, h));
                    if (best != 0) occ += MathF.Atan(best) / (MathF.PI / 2);
                }
            }
            else
            {
                // Generated heights are finite. In this suffix all three
                // cardinal taps have zero fractions in both dimensions.
                // Accumulate cardinal then diagonal in original ray order.
                for (int k = 0; k < 24; k += 6)
                {
                    Tap* c = col + k;
                    Ray* r = rays + k;
                    float a = (r[0].A[c[0].A] - h) / r[0].Length;
                    float b = (r[1].A[c[1].A] - h) / r[1].Length;
                    float d = (r[2].A[c[2].A] - h) / r[2].Length;
                    occ += Angle(a, b, d);
                    occ += Angle(Slope(c + 3, r + 3, h), Slope(c + 4, r + 4, h), Slope(c + 5, r + 5, h));
                }
            }
            float ao = Math.Clamp(1f - occ / 8f, 0f, 1f);
            if (output == null)
                (Rgb.Read(rgb, i) * (floor + strength * ao)).Write(rgb, i);
            else output[i] = ao;
        }
    }
}
