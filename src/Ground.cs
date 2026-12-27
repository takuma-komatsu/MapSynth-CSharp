// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using Dn2Cpp.Runtime;
using System.Runtime.CompilerServices;
using static System.MathF;
using static MapSynth.Noise;
using static MapSynth.GroundPreset;

namespace MapSynth;

// Serial by design. Every deposited object depends on the surface under it.
internal unsafe ref struct Ground
{
    private readonly int n;
    private readonly uint seed;
    private Rng rng;
    private readonly Lattice noise;
    private readonly float texel;
    private readonly float petal1X, petal1Y, petal2X, petal2Y;
    private readonly float* h, rgb, rough;

    private Ground(int size, ulong seed, Scratch scratch, float* h, float* rgb, float* rough)
    {
        n = size;
        this.seed = unchecked((uint)seed);
        rng = new Rng(seed);
        texel = 2f / size;
        petal1X = .48f * Cos(Tau / 3);
        petal1Y = .48f * Sin(Tau / 3);
        petal2X = .48f * Cos(2 * Tau / 3);
        petal2Y = .48f * Sin(2 * Tau / 3);
        noise = new Lattice(scratch, size);
        this.h = h;
        this.rgb = rgb;
        this.rough = rough;
    }

    private static int Cells(float meters) =>
        Math.Max(1, (int)Round(2f / meters, MidpointRounding.AwayFromZero));

    internal static Material Grow(GroundPreset p, int size, ulong seed)
    {
        var tile = new Material(size, 2, true, true);
        using var scratch = new Scratch();
        fixed (float* h = tile.Height, rgb = tile.Albedo, rough = tile.Roughness)
        fixed (Fall* falls = p.Falls)
        {
            var ground = new Ground(size, seed, scratch, h, rgb, rough);
            // The bed blur, each placement grid, the final blur and the
            // horizon table run sequentially. Only the largest plane is live.
            int layers = p.Falls.Length, bytes = size * size * sizeof(float);
            float density = p.Density;
            for (int i = 0; i < layers; i++)
            {
                if (falls[i].Clump > 0 && falls[i].PerM2 * 4 * density >= 1)
                    bytes = Math.Max(bytes, MaskNoise.GridBytes(Cells(falls[i].ClumpMeters), 4));
            }
            float* tmp = (float*)scratch.Alloc(1, bytes);
            using (var bed = new Scratch())
            {
                var broad = new NoiseRows(bed, size, 4, 7, .75f, ground.seed ^ 0xB0);
                var fine = new NoiseRows(bed, size, 48, 3, .5f, ground.seed ^ 0xB1);
                ground.Bed(broad, fine, tmp, p.BedRelief, p.Soil, p.DampSoil, p.SoilRoughness);
            }
            for (int layer = 0; layer < layers; layer++)
            {
                Fall f = falls[layer];
                int count = (int)(f.PerM2 * 4 * density);
                if (count == 0) continue;
                if (f.Clump == 0)
                {
                    ground.Scatter(f, count, default);
                    continue;
                }
                uint fs = ground.seed ^ (0x1000u + (uint)layer * 77u);
                var mask = new MaskNoise(scratch, Cells(f.ClumpMeters), 4, .6f, fs,
                    workspace: tmp, capacity: bytes);
                ground.Scatter(f, count, mask);
            }
            Field.BlurInto(h, h, tmp, size, 1, 1);
            tile.Occlude(scratch, h, null, rgb, .7f, .3f, true, tmp);
        }
        return tile;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Bed(NoiseRows broad, NoiseRows fine, float* tmp, float relief, Rgb soil, Rgb damp, float baseRoughness)
    {
        for (int y = 0; y < n; y++)
        {
            float* a = broad.At(y);
            float* b = fine.At(y);
            for (int x = 0; x < n; x++)
                h[y * n + x] = relief * (.7f * a[x] + .3f * b[x]);
        }
        // Roughness is not live yet. Consume its blurred height in place.
        Field.BlurInto(h, rough, tmp, n, 12, 2);
        for (int i = 0; i < n * n; i++)
        {
            float d = Smooth(0, .4f * relief, rough[i] - h[i]);
            Rgb.Lerp(soil, damp, d).Write(rgb, i);
            rough[i] = baseRoughness - .25f * d;
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Scatter(Fall f, int count, MaskNoise noiseMask)
    {
        int placed = 0;
        for (int tries = 0; placed < count && tries < count * 8; tries++)
        {
            float cx = rng.NextFloat() * n, cy = rng.NextFloat() * n;
            float chance = rng.NextFloat();
            if (f.Clump > 0)
            {
                float mask = .5f + .5f * noiseMask.Sample(cx / n, cy / n);
                if (chance > Lerp(1, Smooth(.45f, .62f, mask), f.Clump)) continue;
            }
            placed++;
            float len = rng.Range(f.MinSize, f.MaxSize) / texel;
            float age = rng.Range(f.MinAge, f.MaxAge);
            Stamp(f, cx, cy, len, age);
        }
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float Sample(float x, float y) => Field.Sample(h, n, x, y);

    // Preserve the nine-point reduction order, including the two diagonals.
    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float Rest(float x, float y, float r, float sag, out float gx, out float gy)
    {
        Tap cx = new(x, n), cy = new(y, n, n);
        float center = Field.Sample(h, cx, cy);
        float right = Field.Sample(h, new Tap(x + r, n), cy), left = Field.Sample(h, new Tap(x - r, n), cy);
        float down = Field.Sample(h, cx, new Tap(y + r, n, n)), up = Field.Sample(h, cx, new Tap(y - r, n, n));
        float d = .7f * r;
        Tap xp = new(x + d, n), xm = new(x - d, n);
        Tap yp = new(y + d, n, n), ym = new(y - d, n, n);
        float a = Field.Sample(h, xp, yp), b = Field.Sample(h, xm, ym);
        float c = Field.Sample(h, xp, ym), e = Field.Sample(h, xm, yp);
        float best = Max(center, Max(Max(right, left), Max(down, up)));
        best = Max(best, Max(Max(a, b), Max(c, e)));
        gx = (right - left) / (2 * Max(r, 1));
        gy = (down - up) / (2 * Max(r, 1));
        return Lerp(best, (center + right + left + down + up + a + b + c + e) / 9, sag);
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Paint(int i, float z, Rgb color, float roughness)
    {
        h[i] = z;
        color.Write(rgb, i);
        rough[i] = roughness;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Stamp(Fall f, float cx, float cy, float len, float age)
    {
        if (f.Kind == Kind.Tuft)
        {
            // Tufts draw their own colors. Each unused normal consumed
            // two consecutive SplitMix words before the blades were placed.
            rng.NextUInt64();
            rng.NextUInt64();
            rng.NextUInt64();
            rng.NextUInt64();
            Tuft(cx, cy, len, f);
            return;
        }
        float tint = 1 + .18f * rng.Normal(), hue = .06f * rng.Normal();
        var humus = new Rgb(f.Dry.R * .35f, f.Dry.G * .3f, f.Dry.B * .28f);
        var c = age < .5f ? Rgb.Lerp(f.Fresh, f.Dry, Smooth(0, .5f, age))
            : Rgb.Lerp(f.Dry, humus, Smooth(.5f, 1, age));
        var col = new Rgb(c.R * tint * (1 + hue), c.G * tint, c.B * tint * (1 - hue));
        switch (f.Kind)
        {
            case Kind.Crumb:
            case Kind.Pebble:
                Pebble(cx, cy, len, col, f.Kind == Kind.Pebble);
                break;
            case Kind.Twig:
            case Kind.Straw:
                Twig(cx, cy, len, col, f.Kind == Kind.Twig);
                break;
            default:
                Leaves(cx, cy, len, age, col, f);
                break;
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Pebble(float cx, float cy, float len, Rgb color, bool pebble)
    {
        float r = Max(.5f * len, .7f);
        float z0 = Rest(cx, cy, r, .7f, out _, out _);
        float flat = pebble ? .5f : .25f;
        float e = rng.Range(.6f, 1), a = rng.NextFloat() * Tau;
        // With r = .7 and e <= 1 the closest non-central lattice point
        // has q >= 1/.7² (well outside, including rotation rounding).
        if (r == .7f)
        {
            float z = z0 - .3f * r * texel * flat + r * texel * flat;
            int i = Field.Index((int)cx, (int)cy, n);
            if (z > h[i]) Paint(i, z, color * (.85f + .3f), pebble ? .55f : .9f);
            return;
        }
        float sa = Sin(a), ca = Cos(a);
        int ri = (int)Ceiling(r);
        for (int dy = -ri; dy <= ri; dy++)
        for (int dx = -ri; dx <= ri; dx++)
        {
            float lx = (dx * ca - dy * sa) / r;
            float ly = (dx * sa + dy * ca) / (r * e);
            float q = lx * lx + ly * ly;
            if (q >= 1) continue;
            float z = z0 - .3f * r * texel * flat + Sqrt(1 - q) * r * texel * flat;
            int i = Field.Index((int)cx + dx, (int)cy + dy, n);
            if (z > h[i]) Paint(i, z, color * (.85f + .3f * (1 - q)), pebble ? .55f : .9f);
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Twig(float cx, float cy, float len, Rgb color, bool twig)
    {
        float rad = twig ? rng.Range(.6f, 1) * Math.Clamp(len * .025f, .7f, 4f) : rng.Range(.5f, .9f);
        float a = rng.NextFloat() * Tau, bend = rng.Normal() * .6f / Max(len, 4);
        int steps = Math.Max(2, (int)len);
        float z0 = twig ? Rest(cx, cy, len * .5f, .35f, out _, out _) : 0;
        float x = cx - Cos(a) * len * .5f, y = cy - Sin(a) * len * .5f;
        for (int s = 0; s < steps; s++)
        {
            float t = (float)s / steps;
            a += bend;
            x += Cos(a);
            y += Sin(a);
            float support = twig ? z0 : Sample(x, y);
            float r = rad * (twig ? 1 - .5f * t : 1 - .3f * t);
            int ri = (int)r;
            float stripe = 1 + .12f * Sin(s * .9f);
            if (ri == 0)
            {
                int i = Field.Index((int)x, (int)y, n);
                float z = support + r * texel * (twig ? .7f + 1 : .3f + .5f);
                if (z > h[i]) Paint(i, z, color * (.7f + .45f) * stripe, .7f);
                continue;
            }
            for (int dy = -ri; dy <= ri; dy++)
            for (int dx = -ri; dx <= ri; dx++)
            {
                float d = Sqrt(dx * dx + dy * dy);
                if (d > r) continue;
                float prof = Sqrt(Max(1 - (d / r) * (d / r), 0));
                float z = support + r * texel * (twig ? .7f + prof : .3f + .5f * prof);
                int i = Field.Index((int)x + dx, (int)y + dy, n);
                if (z > h[i]) Paint(i, z, color * (.7f + .45f * prof) * stripe, .7f);
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Tuft(float cx, float cy, float len, Fall f)
    {
        int blades = 4 + rng.Below(9);
        float z0 = Rest(cx, cy, 2, .5f, out _, out _);
        float lean = rng.NextFloat() * Tau;
        for (int blade = 0; blade < blades; blade++)
        {
            float a = lean + rng.Normal() * .9f;
            float length = len * rng.Range(.5f, 1.2f);
            float w = rng.Range(.6f, 1.1f) * Math.Clamp(length / 25, .6f, 1.5f);
            float curve = rng.Normal() * .03f, tall = length * texel * rng.Range(.1f, .3f);
            var b = rng.Chance(.18f) ? f.Dry : f.Fresh;
            b = new Rgb(b.R * (1 + .2f * rng.Normal()), b.G * (1 + .2f * rng.Normal()), b.B * (1 + .2f * rng.Normal()));
            float x = cx, y = cy;
            int steps = (int)length + 1;
            for (int s = 0; s < steps; s++)
            {
                float t = (float)s / steps;
                a += curve;
                x += Cos(a);
                y += Sin(a);
                float r = Max(w * (1 - .8f * t), .5f);
                int ri = (int)r;
                float z = z0 + tall * Sin(PI * (.15f + .7f * t));
                var c = Rgb.Lerp(b, f.Dry, Smooth(.6f, 1, t) * .6f);
                if (ri == 0)
                {
                    int i = Field.Index((int)x, (int)y, n);
                    float zz = z + .2f * r * texel;
                    if (zz > h[i]) Paint(i, zz, c * (.75f + .35f), .6f);
                    continue;
                }
                for (int dy = -ri; dy <= ri; dy++)
                for (int dx = -ri; dx <= ri; dx++)
                {
                    float d = Sqrt(dx * dx + dy * dy);
                    if (d > r) continue;
                    int i = Field.Index((int)x + dx, (int)y + dy, n);
                    float zz = z + .2f * r * texel * (1 - d / r);
                    if (zz > h[i]) Paint(i, zz, c * (.75f + .35f * (1 - d / r)), .6f);
                }
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Leaves(float cx, float cy, float len, float age, Rgb color, Fall f)
    {
        bool rosette = f.Kind == Kind.Rosette;
        int count = rosette ? 1 + rng.Below(4) : 1;
        float half = len * .5f;
        float holes = Smooth(.45f, 1, age), roughness = Lerp(.45f, .85f, age);
        int cells = (int)Max(n / (len * .4f), 4);
        float zr = Rest(cx, cy, half, rosette ? .2f : .55f, out float gx, out float gy);
        float lift = rosette ? len * texel * rng.Range(.1f, .3f) : 0;
        for (int leaf = 0; leaf < count; leaf++)
        {
            float x = cx, y = cy;
            if (leaf > 0)
            {
                x += rng.Normal() * len * .6f;
                y += rng.Normal() * len * .6f;
            }
            float angle = rng.NextFloat() * Tau;
            float sa = Sin(angle), ca = Cos(angle);
            float width = f.Kind switch
            {
                Kind.Ellipse => rng.Range(.3f, .45f),
                Kind.Lobed => rng.Range(.45f, .6f),
                Kind.Palmate => .95f,
                _ => 1
            };
            float curl = rng.Range(-.1f, .25f) * len * texel * (.3f + .7f * age);
            uint leafSeed = unchecked((uint)rng.NextUInt64());
            // Elliptic and lobed leaves require |u| <= 1, |v| <= .6.
            // The other shapes fit the unit disk. 1.25 exceeds sqrt(1+.6²)
            // with ample room for rotation rounding even for tiny stamps.
            int ri = Math.Min((int)Ceiling(half) + 1, (int)(half * 1.25f));
            for (int dy = -ri; dy <= ri; dy++)
            for (int dx = -ri; dx <= ri; dx++)
            {
                float u = (dx * ca + dy * sa) / half, v = (-dx * sa + dy * ca) / half;
                float inside = LeafShape(f.Kind, u, v, width, out float vein);
                if (inside <= 0) continue;
                float px = x + dx, py = y + dy;
                if (holes > 0)
                {
                    float hn = .5f + .5f * noise.Pair(px / n, py / n, cells, leafSeed);
                    if (hn < holes * (1 - vein) * .9f) continue;
                }
                // Leaves truncate after adding the offset, unlike twigs and pebbles.
                int i = Field.Index((int)px, (int)py, n);
                float plane = zr + gx * dx + gy * dy;
                float cup = curl * (v * v + .3f * u * u);
                float z = Max(plane, h[i] - .4f * texel) + .12f * texel + cup
                    + lift * (1 - .5f * (u * u + v * v)) + .15f * texel * vein;
                if (z > h[i] - .05f * texel)
                {
                    var c = Rgb.Lerp(color, f.Dry, Smooth(.6f, 0, inside) * .35f);
                    Paint(i, Max(z, h[i] + .08f * texel), c * (1 + .18f * vein), roughness);
                }
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private float LeafShape(Kind shape, float u, float v, float width, out float vein)
    {
        vein = 0;
        if (shape == Kind.Ellipse || shape == Kind.Lobed)
        {
            if (Abs(u) > 1 || Abs(v) >= width) return 0;
            float t = (u + 1) * .5f;
            float w = width * Max(Sin(PI * Pow(t, .8f)), 0);
            if (shape == Kind.Lobed) w *= .75f + .25f * Abs(Sin(t * 5 * Tau));
            float inside = w - Abs(v);
            if (inside <= 0) return inside;
            float mid = Smooth(.025f, 0, Abs(v));
            float p = (u - Abs(v) * .8f) * 7;
            float side = Smooth(.03f, 0, Abs(p - Truncate(p) - .5f) * .2f) * Smooth(0, .1f, inside);
            vein = Max(mid, .5f * side);
            return inside;
        }
        if (shape == Kind.Palmate)
        {
            float r = Sqrt(u * u + v * v);
            if (r > 1) return 0;
            float a = Atan2(v, u);
            vein = Smooth(.06f, 0, Abs(Sin(a * 2.5f) * r));
            return .55f + .45f * Pow(Abs(Cos(a * 2.5f)), .6f) - r;
        }
        // A three-lobed outline fits in the unit square. The centers
        // depend only on k * Tau / 3, independent of the leaf rotation.
        if (Abs(u) > 1 || Abs(v) > 1) return 0;
        float x1 = u - petal1X, y1 = v - petal1Y;
        float x2 = u - petal2X, y2 = v - petal2Y;
        float x0 = u - .48f;
        float best = .46f - Sqrt(x0 * x0 + v * v);
        best = Max(best, .46f - Sqrt(x1 * x1 + y1 * y1));
        return Max(best, .46f - Sqrt(x2 * x2 + y2 * y2));
    }
}
