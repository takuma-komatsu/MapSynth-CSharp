// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Dn2Cpp.Runtime;

namespace MapSynth;

// A wrapped bilinear pair. Unit stride selects columns, n selects rows.
internal readonly struct Tap
{
    internal readonly int A, B;
    internal readonly float Fraction;

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Tap(float pos, int n, int stride = 1)
    {
        int left = (int)MathF.Floor(pos);
        Fraction = pos - left;
        int i = Field.Wrap(left, n);
        A = i * stride;
        B = (i + 1 == n ? 0 : i + 1) * stride;
    }
}

public sealed unsafe class Field
{
    public int Size { get; }
    public float[] Data { get; }

    internal static int Count(int size)
    {
        // All layouts, including RGB float byte offsets, fit signed 32-bit arithmetic.
        if (size < 1 || size > 8192)
            throw new ArgumentOutOfRangeException(nameof(size));
        return size * size;
    }

    public Field(int size, float value = 0)
    {
        Data = new float[Count(size)];
        Size = size;
        if (value != 0) Array.Fill(Data, value);
    }

    internal Field(int size, float[] data)
    {
        if (data.Length != Count(size)) throw new ArgumentException(nameof(data));
        Size = size;
        Data = data;
    }

    internal static Field Uninitialized(int n) => new(n, GC.AllocateUninitializedArray<float>(Count(n)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Wrap(int x, int n)
    {
        if (unchecked((uint)x) < (uint)n) return x;
        int r = x % n;
        return r < 0 ? r + n : r;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Index(int x, int y, int n) => Wrap(y, n) * n + Wrap(x, n);

    // Constructors guarantee Size² elements. Wrap maps even int.MinValue
    // into [0,Size), so Index is always within this immutable array length.
    [HotPath(SkipBoundsChecks = true, NoAlloc = true)]
    public float At(int x, int y) => Data[Index(x, y, Size)];

    [HotPath(SkipBoundsChecks = true, NoAlloc = true)]
    public void Set(int x, int y, float value) => Data[Index(x, y, Size)] = value;

    public float Sample(float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) throw new ArgumentOutOfRangeException();
        fixed (float* data = Data) return Sample(data, Size, x % Size, y % Size);
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Sample(float* data, int n, float x, float y) =>
        Sample(data, new Tap(x, n), new Tap(y, n, n));

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Sample(float* data, Tap col, Tap row) =>
        Noise.Lerp(Noise.Lerp(data[row.A + col.A], data[row.A + col.B], col.Fraction),
            Noise.Lerp(data[row.B + col.A], data[row.B + col.B], col.Fraction), row.Fraction);

    public Field Blur(int radius, int passes = 1)
    {
        if (radius < 0 || radius > 8192) throw new ArgumentOutOfRangeException(nameof(radius));
        if (passes < 1) throw new ArgumentOutOfRangeException(nameof(passes));
        var result = Uninitialized(Size);
        using var scratch = new Scratch();
        fixed (float* src = Data, dst = result.Data)
            BlurInto(src, dst, scratch.Floats(Data.Length), Size, radius, passes);
        return result;
    }

    // Each plane spans n*n floats. src and dst may coincide. tmp is always
    // disjoint, so each individual pass below has a non-aliasing contract.
    internal static void BlurInto(float* src, float* dst, float* tmp, int n, int radius, int passes)
    {
        for (int p = 0; p < passes; p++)
        {
            Horizontal(p == 0 ? src : dst, tmp, n, radius);
            Vertical(tmp, dst, n, radius);
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void Horizontal(float* src, float* dst, int n, int radius)
    {
        int width = 2 * radius + 1, first = Wrap(-radius, n);
        for (int y = 0; y < n; y++, src += n, dst += n)
        {
            int start = first;
            for (int x = 0; x < n;)
            {
                // Four adjacent windows. The last load ends at start+width+2.
                if (x <= n - 4 && start + width + 3 <= n)
                {
                    var sums = Vector128<float>.Zero;
                    for (int k = 0; k < width; k++) sums += Vector128.Load(src + start + k);
                    (sums / Vector128.Create((float)width)).Store(dst + x);
                    x += 4;
                    start += 4;
                    if (start == n) start = 0;
                    continue;
                }
                float sum = 0;
                int pos = start, left = width;
                do
                {
                    int end = Math.Min(n, pos + left);
                    left -= end - pos;
                    for (; pos < end; pos++) sum += src[pos];
                    pos = 0;
                } while (left != 0);
                dst[x++] = sum / width;
                if (++start == n) start = 0;
            }
        }
    }

    // Keep the original addition order for each pixel. A running window
    // across pixels would introduce subtraction and round differently.
    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void Vertical(float* src, float* dst, int n, int radius)
    {
        int width = 2 * radius + 1, start = Wrap(-radius, n);
        for (int y = 0; y < n; y++, dst += n)
        {
            int x = 0;
            var divisor = Vector128.Create((float)width);
            for (; x <= n - 8; x += 8)
            {
                var a = Vector128<float>.Zero;
                var b = Vector128<float>.Zero;
                int pos = start;
                for (int k = 0; k < width; k++)
                {
                    float* row = src + pos * n + x;
                    a += Vector128.Load(row);
                    b += Vector128.Load(row + 4);
                    if (++pos == n) pos = 0;
                }
                (a / divisor).Store(dst + x);
                (b / divisor).Store(dst + x + 4);
            }
            for (; x < n; x++)
            {
                float sum = 0;
                int pos = start;
                for (int k = 0; k < width; k++)
                {
                    sum += src[pos * n + x];
                    if (++pos == n) pos = 0;
                }
                dst[x] = sum / width;
            }
            if (++start == n) start = 0;
        }
    }

    public Field Cavity(int radius)
    {
        var result = Blur(radius, 2);
        fixed (float* src = Data, dst = result.Data)
            Subtract(src, dst, Data.Length);
        return result;
    }

    internal static void Cavity(float* src, float* dst, float* tmp, int n, int radius)
    {
        BlurInto(src, dst, tmp, n, radius, 2);
        Subtract(src, dst, n * n);
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void Subtract(float* src, float* dst, int count)
    {
        for (int i = 0; i < count; i++) dst[i] = src[i] - dst[i];
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    internal void Range(out float min, out float max)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        int count = Data.Length;
        fixed (float* src = Data)
        {
            for (int i = 0; i < count; i++)
            {
                float v = src[i];
                // Strict comparisons keep ties (signed zero) and unordered
                // operands on the original MathF path.
                if (!(v > lo)) lo = MathF.Min(lo, v);
                if (!(v < hi)) hi = MathF.Max(hi, v);
            }
        }
        min = lo;
        max = hi;
    }

    public Field Normalized()
    {
        Range(out float min, out float max);
        float scale = 1f / MathF.Max(max - min, 1e-12f);
        var result = Uninitialized(Size);
        fixed (float* src = Data, dst = result.Data)
            Normalize(src, dst, Data.Length, min, scale);
        return result;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static void Normalize(float* src, float* dst, int count, float min, float scale)
    {
        var low = Vector128.Create(min);
        var factor = Vector128.Create(scale);
        int i = 0;
        for (; i <= count - 4; i += 4)
            ((Vector128.Load(src + i) - low) * factor).Store(dst + i);
        for (; i < count; i++) dst[i] = (src[i] - min) * scale;
    }
}
