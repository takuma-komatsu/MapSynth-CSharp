// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using System.Runtime.CompilerServices;
using Dn2Cpp.Runtime;

namespace MapSynth;

public static class Noise
{
    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static unsafe Field Fbm(int size, int cellsX, int cellsY, int octaves, float hurst, uint seed)
    {
        if (cellsX < 1 || cellsY < 1 || octaves < 1 || octaves > 20 ||
            Math.Max(cellsX, cellsY) > (1 << (30 - octaves)) || !(hurst >= 0 && hurst <= 8))
            throw new ArgumentOutOfRangeException();
        var f = Field.Uninitialized(size);
        using var scratch = new Scratch();
        var rows = new NoiseRows(scratch, size, cellsX, cellsY, octaves, hurst, seed);
        fixed (float* dst = f.Data)
            for (int y = 0; y < size; y++) rows.Fill(y, dst + y * size);
        return f;
    }

    public struct Cell
    {
        public float F1, F2, Dx, Dy;
        public uint Id;
    }

    public static Cell Worley(float x, float y, int px, int py, float sx, float sy, float jitter, uint seed)
    {
        if (px < 1 || py < 1 || !(MathF.Abs(x) <= 1e9f && MathF.Abs(y) <= 1e9f))
            throw new ArgumentOutOfRangeException();
        return Search(x, y, px, py, sx, sy, jitter, seed);
    }

    // The internal rock fallback has positive preset periods and samples
    // only the tile plus a small, finite domain warp.
    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    internal static Cell Search(float x, float y, int px, int py, float sx, float sy, float jitter, uint seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        var best = new Cell { F1 = float.MaxValue, F2 = float.MaxValue };
        for (int j = -2; j <= 2; j++)
        {
            int cy = iy + j, wy = Field.Wrap(cy, py);
            for (int i = -2; i <= 2; i++)
            {
                int cx = ix + i, wx = Field.Wrap(cx, px);
                float fx = cx + .5f + jitter * (Rng.Hash(wx, wy, seed) - .5f);
                float fy = cy + .5f + jitter * (Rng.Hash(wx, wy, seed ^ 0x5bd1) - .5f);
                float dx = (x - fx) * sx, dy = (y - fy) * sy;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < best.F1)
                {
                    best.F2 = best.F1;
                    best.F1 = d;
                    best.Id = Rng.Hash2(wx, wy, seed ^ 0x1234);
                    best.Dx = dx;
                    best.Dy = dy;
                }
                else if (d < best.F2) best.F2 = d;
            }
        }
        return best;
    }
}

internal struct Gradient
{
    private float x, y;

    internal static Gradient FromBits(int bits)
    {
        float a = bits * (1f / 16777216f) * MathF.Tau;
        return new Gradient { x = MathF.Cos(a), y = MathF.Sin(a) };
    }

    internal static Gradient At(int x, int y, uint seed) => FromBits((int)(Rng.Hash2(x, y, seed) >> 8));

    internal readonly float Dot(float dx, float dy) => x * dx + y * dy;
    internal static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Interpolate(float a, float right, float c, float d, float u, float v) =>
        1.414f * (a + (right - a) * u + (c - a) * v + (a - right - c + d) * u * v);

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe float Sample(Gradient* top, Gradient* bottom, float dx, float dy, float u, float v) =>
        Interpolate(top[0].Dot(dx, dy), top[1].Dot(dx - 1, dy),
            bottom[0].Dot(dx, dy - 1), bottom[1].Dot(dx - 1, dy - 1), u, v);
}

// An octave only needs the two lattice rows straddling the current scanline.
// Precompute the column coordinates once, preserving x / n * period rounding.
internal unsafe readonly struct NoiseRows
{
    private struct Column { internal int Cell; internal float Dx, Fade; }
    private struct Octave
    {
        internal int Px, Py, Last;
        internal uint Seed;
        internal float Amp;
        internal Column* Columns;
        internal Gradient* Top, Bottom;
    }

    private readonly int size, count;
    private readonly float norm;
    private readonly Octave* levels;
    private readonly float* row;

    internal NoiseRows(Scratch scratch, int size, int cells, int count, float hurst, uint seed)
        : this(scratch, size, cells, cells, count, hurst, seed) { }

    internal NoiseRows(Scratch scratch, int size, int px, int py, int count, float hurst, uint seed,
        float offset = 0)
    {
        this.size = size;
        this.count = count;
        int total = 0;
        for (int o = 0; o < count; o++)
        {
            int period = px << o;
            total += 2 * (period <= 2 * size ? period + 1 : 2 * size);
        }
        // One allocation per field. Pointer-bearing octaves come first,
        // followed by three sections requiring only float alignment.
        int bytes = checked(count * sizeof(Octave) + size * count * sizeof(Column)
            + total * sizeof(Gradient) + size * sizeof(float));
        levels = (Octave*)scratch.Alloc(1, bytes);
        Column* columns = (Column*)(levels + count);
        Gradient* gradients = (Gradient*)(columns + size * count);
        row = (float*)(gradients + total);
        float amp = 1, decay = MathF.Pow(2f, -hurst);
        norm = 0;
        for (int o = 0; o < count; o++, px *= 2, py *= 2)
        {
            Octave* level = levels + o;
            level->Px = px;
            level->Py = py;
            level->Last = -2;
            level->Seed = unchecked(seed + (uint)o * 7919u);
            level->Amp = amp;
            norm += amp;
            amp *= decay;
            level->Columns = columns + o * size;
            for (int x = 0; x < size; x++)
            {
                float t = (x + offset) / size * px;
                // 0 <= t < px, with a seam guard for a rounded upper endpoint.
                int cell = (int)t;
                float dx = t - cell;
                level->Columns[x] = new Column { Cell = cell == px ? 0 : cell, Dx = dx, Fade = Gradient.Fade(dx) };
            }
            int width = px <= 2 * size ? px + 1 : 2 * size;
            level->Top = gradients;
            level->Bottom = gradients + width;
            gradients += 2 * width;
        }
    }

    internal float* At(int y)
    {
        Fill(y, row);
        return row;
    }

    private static void Populate(Octave* level, Gradient* dst, int y, int n)
    {
        int px = level->Px;
        uint seed = level->Seed;
        if (px <= 2 * n)
        {
            for (int x = 0; x < px; x++) dst[x] = Gradient.At(x, y, seed);
            dst[px] = dst[0];
        }
        else
        {
            // A public period can be much larger than the image. Materialize
            // just the left and right endpoint for each actual sample.
            for (int x = 0; x < n; x++)
            {
                int l = level->Columns[x].Cell;
                dst[2 * x] = Gradient.At(l, y, seed);
                dst[2 * x + 1] = Gradient.At(l + 1 == px ? 0 : l + 1, y, seed);
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    internal void Fill(int y, float* dst)
    {
        int n = size;
        float v = y / (float)n;
        for (int o = 0; o < count; o++)
        {
            Octave* level = levels + o;
            float pos = v * level->Py;
            int t = (int)pos;
            float dy = pos - t, fade = Gradient.Fade(dy);
            if (t == level->Py) t = 0;
            int b = t + 1 == level->Py ? 0 : t + 1;
            Column* columns = level->Columns;
            float amp = level->Amp;
#if MAPSYNTH_BASELINE
            for (int x = 0; x < n; x++)
            {
                Column c = columns[x];
                int l = c.Cell, r = l + 1 == level->Px ? 0 : l + 1;
                uint s = level->Seed;
                float g = Gradient.Interpolate(Gradient.At(l, t, s).Dot(c.Dx, dy), Gradient.At(r, t, s).Dot(c.Dx - 1, dy),
                    Gradient.At(l, b, s).Dot(c.Dx, dy - 1), Gradient.At(r, b, s).Dot(c.Dx - 1, dy - 1), c.Fade, fade);
                dst[x] = (o == 0 ? 0 : dst[x]) + amp * g;
            }
#else
            if (level->Last != t)
            {
                if (level->Last + 1 == t)
                {
                    Gradient* tmp = level->Top;
                    level->Top = level->Bottom;
                    level->Bottom = tmp;
                }
                else Populate(level, level->Top, t, n);
                Populate(level, level->Bottom, b, n);
                level->Last = t;
            }
            Gradient* top = level->Top;
            Gradient* bottom = level->Bottom;
            bool dense = level->Px <= 2 * n;
            for (int x = 0; x < n; x++)
            {
                Column c = columns[x];
                int j = dense ? c.Cell : 2 * x;
                float g = Gradient.Sample(top + j, bottom + j, c.Dx, dy, c.Fade, fade);
                dst[x] = (o == 0 ? 0 : dst[x]) + amp * g;
            }
#endif
        }
        for (int x = 0; x < n; x++) dst[x] /= norm;
    }
}

// Repeated, non-grid queries with a fixed seed (placement masks). Only small
// internal periods are admitted. Duplicate both seams to avoid wrapping taps.
internal unsafe readonly struct MaskNoise
{
    private readonly Gradient* data;
    private readonly int cells, count;
    private readonly float decay, norm;
    private readonly uint seed;

    internal static int GridBytes(int cells, int count)
    {
        if (cells < 1 || count < 1 || count > 8 || cells > (128 >> (count - 1)))
            throw new ArgumentOutOfRangeException();
        int length = 0;
        for (int o = 0; o < count; o++)
        {
            int stride = (cells << o) + 1;
            length += stride * stride;
        }
        return length * sizeof(Gradient);
    }

    internal MaskNoise(Scratch scratch, int cells, int count, float hurst, uint seed, bool cache = true,
        void* workspace = null, int capacity = 0)
    {
        int bytes = GridBytes(cells, count);
        this.cells = cells;
        this.count = count;
        this.seed = seed;
        decay = MathF.Pow(2f, -hurst);
        norm = 0;
        float amp = 1;
        for (int o = 0; o < count; o++)
        {
            norm += amp;
            amp *= decay;
        }
        data = null;
#if !MAPSYNTH_BASELINE
        if (!cache) return;
        data = (Gradient*)(workspace != null && capacity >= bytes ? workspace : scratch.Alloc(1, bytes));
        Gradient* p = data;
        for (int o = 0; o < count; o++)
        {
            int n = cells << o;
            uint s = unchecked(seed + (uint)o * 7919u);
            for (int y = 0; y <= n; y++)
            for (int x = 0; x <= n; x++)
                *p++ = Gradient.At(x == n ? 0 : x, y == n ? 0 : y, s);
        }
#endif
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    internal float Sample(float u, float v)
    {
        float sum = 0, amp = 1;
        Gradient* p = data;
        for (int o = 0; o < count; o++)
        {
            int n = cells << o, stride = n + 1;
            float x = u * n, y = v * n;
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float dx = x - ix, dy = y - iy;
            int l = Field.Wrap(ix, n), t = Field.Wrap(iy, n);
            if (p == null)
            {
                int r = l + 1 == n ? 0 : l + 1, b = t + 1 == n ? 0 : t + 1;
                uint s = unchecked(seed + (uint)o * 7919u);
                sum += amp * Gradient.Interpolate(Gradient.At(l, t, s).Dot(dx, dy), Gradient.At(r, t, s).Dot(dx - 1, dy),
                    Gradient.At(l, b, s).Dot(dx, dy - 1), Gradient.At(r, b, s).Dot(dx - 1, dy - 1), Gradient.Fade(dx), Gradient.Fade(dy));
            }
            else
            {
                Gradient* top = p + t * stride + l;
                sum += amp * Gradient.Sample(top, top + stride, dx, dy, Gradient.Fade(dx), Gradient.Fade(dy));
                p += stride * stride;
            }
            amp *= decay;
        }
        return sum / norm;
    }
}

// Per-leaf and joint samples can leave the tile. Keep the full 24-bit
// gradient key, plus one so a cleared entry cannot match angle zero.
internal unsafe readonly struct Lattice
{
#if !MAPSYNTH_BASELINE
    private struct Entry { internal int Key; internal Gradient Value; }
    private readonly Entry* cache;
#endif
    private readonly float decay;
#if !MAPSYNTH_BASELINE
    private readonly int mask;
#endif

    internal Lattice(Scratch scratch, int size)
    {
#if !MAPSYNTH_BASELINE
        int length = size < 128 ? 512 : 4096;
        mask = length - 1;
        cache = (Entry*)scratch.Alloc(length, sizeof(Entry), true);
#endif
        decay = MathF.Pow(2f, -.5f);
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float Dot(int x, int y, uint seed, float dx, float dy)
    {
        int bits = (int)(Rng.Hash2(x, y, seed) >> 8);
#if MAPSYNTH_BASELINE
        return Gradient.FromBits(bits).Dot(dx, dy);
#else
        Entry* g = cache + (bits & mask);
        if (g->Key != bits + 1)
        {
            g->Value = Gradient.FromBits(bits);
            g->Key = bits + 1;
        }
        return g->Value.Dot(dx, dy);
#endif
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float Sample(float u, float v, int n, uint seed)
    {
        float x = u * n, y = v * n;
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float dx = x - ix, dy = y - iy;
        int l = Field.Wrap(ix, n), t = Field.Wrap(iy, n);
        int r = l + 1 == n ? 0 : l + 1, b = t + 1 == n ? 0 : t + 1;
        return Gradient.Interpolate(Dot(l, t, seed, dx, dy), Dot(r, t, seed, dx - 1, dy),
            Dot(l, b, seed, dx, dy - 1), Dot(r, b, seed, dx - 1, dy - 1), Gradient.Fade(dx), Gradient.Fade(dy));
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    internal float Pair(float u, float v, int cells, uint seed) =>
        (0f + Sample(u, v, cells, seed) + decay * Sample(u, v, cells * 2, unchecked(seed + 7919u))) / (1f + decay);
}
