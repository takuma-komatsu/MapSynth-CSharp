// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using Dn2Cpp.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static System.MathF;
using static MapSynth.Noise;

namespace MapSynth;

public sealed class RockPreset : Preset
{
    public float BlockStep { get; set; } = .04f;
    public float FacetTilt { get; set; } = .00006f;
    public int Facets { get; set; } = 9;
    public float RoughAmplitude { get; set; } = .022f;
    public float RoundRadius { get; set; } = 6;
    public float RoundDepth { get; set; } = .004f;
    public float JointDepth { get; set; } = .003f;
    public float StainWidth { get; set; } = 5;
    public float ChipsPerSquareMeter { get; set; } = 1800;
    public Rgb Dark { get; set; } = new(.050f, .037f, .025f);
    public Rgb Mid { get; set; } = new(.090f, .064f, .041f);
    public Rgb Crust { get; set; } = new(.150f, .100f, .061f);

    public RockPreset() : base("rock_face", true) { }

    internal override Material Generate(int size, ulong seed)
    {
        Check(Facets, 1, 1024, nameof(Facets));
        Check(BlockStep, 0, 1, nameof(BlockStep));
        Check(FacetTilt, 0, .01f, nameof(FacetTilt));
        Check(RoughAmplitude, 0, 1, nameof(RoughAmplitude));
        Check(RoundRadius, .01f, 128, nameof(RoundRadius));
        Check(RoundDepth, .00001f, 1, nameof(RoundDepth));
        Check(JointDepth, 0, 1, nameof(JointDepth));
        Check(StainWidth, .01f, 128, nameof(StainWidth));
        Check(ChipsPerSquareMeter, 0, 20000, nameof(ChipsPerSquareMeter));
        return Rock.Grow(this, size, seed);
    }
}

internal unsafe ref struct Rock
{
    private readonly RockPreset p;
    private readonly int n;
    private readonly float scale, texel;
    private readonly uint seed;
    private readonly Lattice noise;
    private Rng rng;
    private readonly float* dist, h, rgb, crust;
    private readonly int* block;

    private Rock(RockPreset preset, int size, ulong seed, Scratch scratch, float* h, float* rgb, float* rough)
    {
        p = preset;
        n = size;
        scale = n / 1024f;
        texel = 2f / size;
        this.seed = unchecked((uint)seed);
        rng = new Rng(seed);
        noise = new Lattice(scratch, size);
        this.h = h;
        this.rgb = rgb;
        crust = rough;
        dist = scratch.Floats(n * n);
        block = (int*)scratch.Alloc(n * n, sizeof(int));
    }

    internal static Material Grow(RockPreset preset, int size, ulong seed)
    {
        var tile = new Material(size, 2, true, false);
        using var scratch = new Scratch();
        fixed (float* h = tile.Height, rgb = tile.Albedo, rough = tile.Roughness)
        {
            var rock = new Rock(preset, size, seed, scratch, h, rgb, rough);
            Point* path = (Point*)scratch.Alloc(2 * size + 3, sizeof(Point));
            rock.Joints(-.72f, .06f, 4, 0, .9f, path);
            rock.Joints(.75f, .2f, 10, 0, .5f, path);
            rock.Joints(-.2f, .6f, 14, 160, .45f, path);
            rock.Distance();
            // The flood stack expires before cavity. Albedo is still unused
            // and crust remains in roughness until Color consumes each pixel.
            float* cavity = scratch.Floats(size * size);
            rock.Blocks((int*)cavity);
            rock.Fracture();
            Field.Cavity(h, cavity, rgb, size, (int)(10 * rock.scale) + 1);
            rock.Color(cavity);
            if (preset.ChipsPerSquareMeter >= .25f)
                rock.Chips(cavity, new MaskNoise(scratch, 10, 3, .5f, rock.seed ^ 0xCB));
            tile.Occlude(scratch, h, null, rgb, .55f, .45f, true, cavity);
        }
        return tile;
    }

    private struct Point { internal float X, Y; }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Joints(float angle, float spread, int count, float length, float aperture, Point* path)
    {
        for (int joint = 0; joint < count; joint++)
        {
            float sx, sy;
            int guard = 0;
            do
            {
                sx = rng.NextFloat() * n;
                sy = rng.NextFloat() * n;
                guard++;
            } while (h[Field.Index((int)sx, (int)sy, n)] != 0 && guard <= 50);

            float a0 = angle + spread * rng.Normal();
            float maxLength = length > 0 ? length * scale * rng.Range(.5f, 1.6f) : 1.6f * n;
            // Each arm takes at most ceil(0.8*n) steps. Finish both arms
            // before writing the raster so a joint cannot hit itself.
            int first = n, last = n;
            path[n] = new Point { X = sx, Y = sy };
            for (int dir = 1; dir >= -1; dir -= 2)
            {
                float x = sx, y = sy, a = a0;
                for (int step = 0; step < maxLength * .5f; step++)
                {
                    a += .06f * rng.Normal();
                    a = a0 + Math.Clamp(a - a0, -.35f, .35f);
                    float dx = dir * Cos(a), dy = dir * Sin(a);
                    x += dx;
                    y += dy;
                    int ahead = Field.Index((int)(x + dx * 2), (int)(y + dy * 2), n);
                    path[dir > 0 ? --first : ++last] = new Point { X = x, Y = y };
                    if (h[ahead] > 0 && step >= 3) break;
                }
            }
            for (int k = first; k <= last; k++)
            {
                float x = path[k].X, y = path[k].Y;
                float t = Abs((float)(k - first) / (last - first + 1) - .5f) * 2;
                float w = aperture * scale * (1 - .5f * Smooth(.7f, 1, t))
                    * (.75f + .5f * (.5f + .5f * noise.Pair(x / n, y / n, 24, seed ^ 0xA9)));
                int r = (int)Ceiling(w);
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Sqrt(dx * dx + dy * dy) > w) continue;
                    int i = Field.Index((int)x + dx, (int)y + dy, n);
                    h[i] = Max(h[i], Max(w, .6f));
                }
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Distance()
    {
        for (int i = 0; i < n * n; i++) dist[i] = h[i] > 0 ? 0 : 1e6f;
        const float diagonal = 1.41421356237f;
        for (int pass = 0; pass < 4; pass++)
        {
            int step = pass % 2 == 0 ? 1 : -1;
            int start = step > 0 ? 0 : n - 1;
            for (int y = start; y >= 0 && y < n; y += step)
            {
                int prev = Field.Wrap(y - step, n) * n;
                for (int x = start; x >= 0 && x < n; x += step)
                {
                    int i = y * n + x;
                    int a = x == start ? n - 1 - start : x - step;
                    int b = x == n - 1 - start ? start : x + step;
                    float d = Min(dist[i], dist[y * n + a] + 1);
                    d = Min(d, dist[prev + x] + 1);
                    d = Min(d, dist[prev + a] + diagonal);
                    dist[i] = Min(d, dist[prev + b] + diagonal);
                }
            }
        }
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Neighbor(int i, int x, int k) => k switch
    {
        0 => x + 1 == n ? i - x : i + 1,
        1 => x == 0 ? i + n - 1 : i - 1,
        2 => i + n >= n * n ? x : i + n,
        _ => i < n ? i + n * (n - 1) : i - n
    };

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Blocks(int* stack)
    {
        NativeMemory.Fill(block, (nuint)(n * n * sizeof(int)), 255);
        // Mark at push time. Each rock texel can enter this stack only once.
        int id = 0, top = 0;
        for (int start = 0; start < n * n; start++)
        {
            if (h[start] > 0 || block[start] != -1) continue;
            block[start] = id;
            stack[top++] = start;
            while (top > 0)
            {
                int i = stack[--top];
                int x = i % n;
                for (int k = 0; k < 4; k++)
                {
                    int j = Neighbor(i, x, k);
                    if (h[j] != 0 || block[j] != -1) continue;
                    block[j] = id;
                    stack[top++] = j;
                }
            }
            id++;
        }
        for (int pass = 0; pass < 8; pass++)
        {
            bool changed = false;
            for (int i = 0; i < n * n; i++)
            {
                if (block[i] != -1) continue;
                for (int k = 0; k < 4; k++)
                {
                    int b = block[Neighbor(i, i % n, k)];
                    if (b == -1) continue;
                    block[i] = b;
                    changed = true;
                    break;
                }
            }
            if (!changed) break;
        }
    }

    private float BlockHash(int b, int k) => Rng.Hash(b, k, seed ^ 0xB10C);
    private static float Square(float v) => v * v;

    private void Fracture()
    {
        using var scratch = new Scratch();
        int facets = p.Facets;
        var planes = new RockCells(scratch, facets, .9f, seed ^ 0xFA7);
        var bumps = new RockCells(scratch, 22, 1, seed ^ 0x4B1);
        var warp = new NoiseRows(scratch, n, 8, 2, .5f, seed ^ 0xFA);
        var low = new NoiseRows(scratch, n, 6, 8, .8f, seed ^ 0xF0);
        var mid = new NoiseRows(scratch, n, 20, 5, .65f, seed ^ 0xF1);
        var high = new NoiseRows(scratch, n, 96, 3, .5f, seed ^ 0xF2);
        var knob = new NoiseRows(scratch, n, 8, 2, .5f, seed ^ 0x4B);
        var coat = new NoiseRows(scratch, n, 12, 4, .6f, seed ^ 0xC2);
        float* sin = scratch.Floats(n);
        for (int x = 0; x < n; x++) sin[x] = Sin(Tau * (x / (float)n));
        for (int y = 0; y < n; y++)
            FractureRow(y, facets, planes, bumps, sin, warp.At(y), low.At(y), mid.At(y),
                high.At(y), knob.At(y), coat.At(y));
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void FractureRow(int y, int facets, RockCells planes, RockCells bumps, float* sin,
        float* warp, float* low, float* mid, float* high, float* knob, float* coat)
    {
        float v = y / (float)n;
        float step = p.BlockStep, jointDepth = p.JointDepth, facetTilt = p.FacetTilt;
        float amplitude = p.RoughAmplitude, roundDepth = p.RoundDepth, radius = p.RoundRadius * scale;
        int previous = -2; // Labels are -1 or a nonnegative flood index.
        float off = 0, tx = 0, ty = 0, depth = 0;
        for (int x = 0; x < n; x++)
        {
            int i = y * n + x, b = block[i];
            float u = x / (float)n;
            if (b != previous)
            {
                off = step * (BlockHash(b, 1) - .5f) * 2;
                tx = BlockHash(b, 6) - .5f;
                ty = (BlockHash(b, 7) - .5f) * sin[y];
                depth = jointDepth * (.6f + .4f * BlockHash(b, 3));
                previous = b;
            }
            var c = planes.Sample(u * facets + .3f * warp[x], v * facets);
            float fx = ((c.Id >> 4) & 255) / 255f - .5f, fy = ((c.Id >> 12) & 255) / 255f - .5f;
            float facet = facetTilt * (fx * c.Dx + fy * c.Dy) * n / facets * 2 * Smooth(0, .35f, c.F2 - c.F1);
            float fr = amplitude * (.45f * low[x] + .4f * mid[x] + .05f * high[x]);
            var kn = bumps.Sample(u * 22 + .4f * knob[x], v * 22);
            float knobs = .009f * Square(1 - Min(kn.F1, 1)) * (.5f + ((kn.Id >> 9) & 255) / 255f);
            float tilt = .04f / Tau * (tx * sin[x] + ty);
            float d = dist[i];
            float rounded = roundDepth * Square(1 - Smooth(0, radius, d));
            float joint = depth * (1 - Smooth(0, 1 + 2.5f * scale, d));
            h[i] = off + tilt + facet + fr + knobs - rounded - joint;
            crust[i] = (.5f + .5f * coat[x]) * Smooth(2, 30 * scale, d);
        }
    }

    private void Color(float* cavity)
    {
        using var scratch = new Scratch();
        var mottle = new NoiseRows(scratch, n, 5, 5, .6f, seed ^ 0xC0);
        var stain = new NoiseRows(scratch, n, 9, 5, .7f, seed ^ 0x57A);
        var rust = new NoiseRows(scratch, n, 7, 4, .6f, seed ^ 0xA6);
        for (int y = 0; y < n; y++) ColorRow(y, cavity, mottle.At(y), stain.At(y), rust.At(y));
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void ColorRow(int y, float* cavity, float* mottle, float* stains, float* rust)
    {
        Rgb mid = p.Mid, dark = p.Dark, coat = p.Crust;
        float stainWidth = p.StainWidth * scale, depth = .4f * p.RoundDepth;
        for (int x = 0; x < n; x++)
        {
            int i = y * n + x;
            float m = .5f + .5f * mottle[x];
            float stain = Smooth(.1f, .45f, stains[x]);
            var c = Rgb.Lerp(mid, dark, Math.Clamp(stain + .3f * (BlockHash(block[i], 5) - .5f), 0, 1));
            float orange = Smooth(.2f, .6f, rust[x]);
            c = Rgb.Lerp(c, new Rgb(c.R * 1.35f, c.G * 1.05f, c.B * .8f), orange);
            c = Rgb.Lerp(c, coat, .6f * crust[i] * Smooth(.4f, .9f, m));
            float wet = 1 - Smooth(0, stainWidth, dist[i]);
            float cv = Math.Clamp(cavity[i] / depth, -1, 1);
            (c * (1 - .12f * wet) * (1 + .25f * cv)).Write(rgb, i);
            crust[i] = .78f - .18f * wet + .08f * crust[i];
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Chips(float* cavity, MaskNoise mask)
    {
        int count = (int)(p.ChipsPerSquareMeter * 4);
        int placed = 0;
        float depth = -.5f * p.RoundDepth;
        var grey = new Rgb(.16f, .12f, .085f);
        var tan = new Rgb(.26f, .21f, .15f);
        for (int tries = 0; placed < count && tries < count * 30; tries++)
        {
            float cx = rng.NextFloat() * n, cy = rng.NextFloat() * n;
            int i = Field.Index((int)cx, (int)cy, n);
            float near = Exp(-dist[i] / (6 * scale));
            float hollow = Smooth(0, depth, cavity[i]);
            float pocket = Smooth(.1f, .5f, mask.Sample(cx / n, cy / n));
            if (rng.NextFloat() > (.85f * near + .15f * hollow) * pocket) continue;
            placed++;
            float r = (rng.Chance(.08f) ? rng.Range(5, 14) : rng.Range(1, 4.5f)) * scale;
            float e = rng.Range(.5f, 1), a = rng.NextFloat() * Tau;
            float sa = Sin(a), ca = Cos(a);
            var c = Rgb.Lerp(grey, tan, rng.NextFloat());
            c = new Rgb(c.R * (.8f + .4f * rng.NextFloat()), c.G * (.8f + .4f * rng.NextFloat()),
                c.B * (.8f + .4f * rng.NextFloat()));
            float bottom = h[i];
            int ri = (int)Ceiling(r) + 1;
            float lob = rng.Range(0, Tau);
            for (int dy = -ri; dy <= ri; dy++)
            for (int dx = -ri; dx <= ri; dx++)
            {
                float lx = (dx * ca - dy * sa) / r, ly = (dx * sa + dy * ca) / (r * e);
                float len = Sqrt(lx * lx + ly * ly);
                if (len > 1.22f) continue; // Minimum lobe factor is 0.82.
                float rr = len * (1 + .18f * Cos(3 * Atan2(ly, lx) + lob));
                if (rr >= 1) continue;
                float z = bottom + r * texel * .35f * Sqrt(1 - rr * rr) + .0015f * (1 - rr);
                int k = Field.Index((int)cx + dx, (int)cy + dy, n);
                if (z <= h[k]) continue;
                h[k] = z;
                // Rust signum distinguishes +0 and -0 at the centre of each chip.
                float facet = .85f + .3f * (CopySign(1, lx * 1.3f + ly * .7f) * .5f + .5f);
                (c * facet).Write(rgb, k);
                crust[k] = .85f;
            }
        }
    }
}
