// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Dn2Cpp.Runtime;
using static System.MathF;
using static MapSynth.Noise;

namespace MapSynth;

public sealed class BarkPreset : Preset
{
    public int Years { get; set; } = 40;
    public float CriticalWidth { get; set; } = 190;
    public float Wander { get; set; } = .09f;
    public float MeanLength { get; set; } = 520;
    public float Lean { get; set; } = .45f;
    public float MaxOpening { get; set; } = 26;
    public float MaxDepth { get; set; } = .006f;
    public float FlakeDensity { get; set; } = 2;
    public float ScaleLift { get; set; } = .0045f;
    public float Shards { get; set; }
    public float Ridge { get; set; }
    public float Knots { get; set; }
    public float Moss { get; set; }
    public Rgb Face { get; set; } = new(.075f, .052f, .036f);
    public Rgb Furrow { get; set; } = new(.030f, .019f, .012f);
    public Rgb MossColor { get; set; } = new(.06f, .09f, .02f);

    public BarkPreset() : base("bark", true) { }

    internal override Material Generate(int size, ulong seed)
    {
        Check(Years, 1, 200, nameof(Years));
        Check(CriticalWidth, 40, 600, nameof(CriticalWidth));
        Check(Wander, 0, .4f, nameof(Wander));
        Check(MeanLength, 100, 2500, nameof(MeanLength));
        Check(Lean, 0, 1.2f, nameof(Lean));
        Check(MaxOpening, 4, 80, nameof(MaxOpening));
        Check(MaxDepth, .001f, .03f, nameof(MaxDepth));
        Check(FlakeDensity, 0, 8, nameof(FlakeDensity));
        Check(ScaleLift, 0, .015f, nameof(ScaleLift));
        Check(Shards, 0, 8, nameof(Shards));
        Check(Ridge, 0, .02f, nameof(Ridge));
        Check(Knots, 0, 20, nameof(Knots));
        Check(Moss, 0, 1, nameof(Moss));
        return Bark.Grow(this, size, seed);
    }
}

internal unsafe ref struct Bark
{
    private const float InitialRadius = .12f;
    private readonly BarkPreset p;
    private readonly int n;
    private readonly float scale;
    private readonly uint seed;
    private Rng rng;
    private readonly float* h, rgb, furrow, young, grain, slope, edge, tone;
    private readonly Knot* knots;
    private readonly int knotCount;
    private readonly float* core, wood;

    private struct Knot
    {
        internal float X, Y, R, Tilt;
        internal bool Cut;
    }

    private struct Entry
    {
        internal float X, Opening, Depth, Youth;
    }

    private struct Point { internal int Row; internal float X; }

    private Bark(BarkPreset preset, int size, ulong seed, Scratch scratch, float* h, float* rgb, float* rough)
    {
        p = preset;
        n = size;
        scale = size / 1024f;
        this.seed = unchecked((uint)seed);
        rng = new Rng(seed);
        this.h = h;
        this.rgb = rgb;
        tone = rough;
        int count = n * n;
        furrow = scratch.Floats(count);
        young = scratch.Floats(count);
        edge = scratch.Floats(count, true);
        // Final color runs forward. Before pixel i the last RGB write was
        // 3*i-1, strictly below 2*count+i, the next AO value to consume.
        grain = rgb + 2 * count;
        var kr = new Rng(seed ^ 0x6B07);
        knotCount = (int)Floor(p.Knots + kr.NextFloat());
        knots = null;
        core = wood = null;
        slope = grain;
        if (knotCount > 0)
        {
            knots = (Knot*)scratch.Alloc(knotCount, sizeof(Knot));
            core = scratch.Floats(count, true);
            wood = scratch.Floats(count, true);
            slope = rgb;
            for (int i = 0; i < knotCount; i++)
                knots[i] = new Knot
                {
                    X = kr.NextFloat() * n, Y = kr.NextFloat() * n,
                    R = 30 * scale * kr.Range(.6f, 1.5f), Cut = kr.Chance(.6f), Tilt = kr.Range(-.4f, .4f)
                };
        }
    }

    internal static Material Grow(BarkPreset p, int size, ulong seed)
    {
        // Empty rows and untouched flake tones must start at zero.
        var tile = new Material(size, 1);
        using var scratch = new Scratch();
        fixed (float* h = tile.Height, rgb = tile.Albedo, rough = tile.Roughness)
        {
            var bark = new Bark(p, size, seed, scratch, h, rgb, rough);
            float* tmp = scratch.Floats(size * size);
            uint s = bark.seed;
            bark.Grain(tmp, new NoiseRows(scratch, size, 6, 4, .7f, s ^ 0xA1),
                new NoiseRows(scratch, size, 4, 3, .5f, s ^ 0x6A));
            bark.Cracks(tmp);
            Field.BlurInto(h, h, tmp, size, (int)bark.scale + 1, 2);
            for (int i = 0; i < bark.knotCount; i++) bark.DrawKnot(bark.knots[i]);
            var fibre = new NoiseRows(scratch, size, 96, 6, 3, .6f, s ^ 0xF1);
            var wobble = new NoiseRows(scratch, size, 4, 4, .8f, s ^ 0x77);
            float amplitude = p.Ridge;
            var ridge = amplitude == 0 ? default : new NoiseRows(scratch, size, 16, 2, 4, .55f, s ^ 0x2D);
            bark.Fibres(tmp, fibre, wobble, ridge, amplitude);
            if (p.FlakeDensity > 0)
            {
                // Small tiles touch only a fraction of the 64² + 128² grid.
                using var mask = new Scratch();
                bark.Flakes(tmp, false, new MaskNoise(mask, 64, 2, .5f, s ^ 0x3D, size >= 128));
            }
            if (p.Shards > 0) bark.Flakes(tmp, true, default);
            bark.ScalesAndGrit(scratch);

            // Grain, wobble and slope are dead. Reuse their planes for AO,
            // cavity and the intermediate blur before writing final RGB.
            tile.Occlude(scratch, h, bark.grain, null, 0, 0, true, tmp);
            Field.Cavity(h, tmp, rgb, size, (int)(4 * bark.scale) + 1);
            bark.Color(scratch, bark.grain, tmp);
        }
        return tile;
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private float Mod(float d)
    {
        float r = d > -n && d < n ? d : d % n;
        return r < 0 ? r + n : r;
    }

    private float Delta(float d)
    {
        float r = Mod(d);
        return r > .5f * n ? r - n : r;
    }

    private static float Sq(float v) => v * v;

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Grain(float* tough, NoiseRows strength, NoiseRows lean)
    {
        float leanScale = p.Lean;
        for (int y = 0; y < n; y++)
        {
            float* a = strength.At(y);
            float* b = lean.At(y);
            for (int x = 0; x < n; x++)
            {
                int i = y * n + x;
                tough[i] = 1 + .35f * a[x];
                float g = grain[i] = leanScale * b[x];
                if (knotCount == 0) continue;
                for (int j = 0; j < knotCount; j++)
                {
                    Knot k = knots[j];
                    float dx = Delta(x + .5f - k.X), dy = Delta(y + .5f - k.Y);
                    float r2 = dx * dx + dy * dy, radius = 1.5f * k.R;
                    if (r2 > 36 * radius * radius) continue;
                    r2 = Max(r2, .25f * radius * radius);
                    float q = radius * radius / r2;
                    float vy = 1 - q + 2 * q * dx * dx / r2;
                    float vx = -2 * q * dx * dy / r2;
                    g += Math.Clamp(vx / Max(vy, .15f), -1.2f, 1.2f);
                }
                slope[i] = g;
            }
        }
    }

    private bool InKnot(float x, float y)
    {
        for (int i = 0; i < knotCount; i++)
        {
            Knot k = knots[i];
            if (Sq(Delta(x - k.X)) + Sq(Delta(y - k.Y)) < Sq(1.1f * k.R)) return true;
        }
        return false;
    }

    private struct Row
    {
        internal Entry* Items;
        internal int Count, Capacity;

        // At most one insertion per path per row. Even 200 * (8192/3)
        // entries round up to a capacity of 2^20, well within byte offsets.
        internal void Insert(Scratch scratch, int at, Entry value)
        {
            if (Count == Capacity)
            {
                int capacity = 2 * Capacity;
                Entry* expanded = (Entry*)scratch.Alloc(capacity, sizeof(Entry));
                NativeMemory.Copy(Items, expanded, (nuint)(Count * sizeof(Entry)));
                Items = expanded;
                Capacity = capacity;
            }
            if (at < Count)
                NativeMemory.Copy(Items + at, Items + at + 1, (nuint)((Count - at) * sizeof(Entry)));
            Items[at] = value;
            Count++;
        }
    }

    // Rust partition_point uses <= when finding neighbors and < for insertion.
    private static int Partition(Row row, float x, bool inclusive)
    {
        int lo = 0, hi = row.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            float pos = row.Items[mid].X;
            if (inclusive ? pos <= x : pos < x) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private void Cracks(float* tough)
    {
        // Most rows fit the initial slab. Larger rows grow independently.
        // All versions of the rows are released together after rasterization.
        using var scratch = new Scratch();
        var ragged = new NoiseRows(scratch, n, 64, 64, 3, .7f, seed ^ 0x4A6, .5f);
        Row* rows = (Row*)scratch.Alloc(n, sizeof(Row));
        const int capacity = 16;
        Entry* entries = (Entry*)scratch.Alloc(n * capacity, sizeof(Entry));
        for (int y = 0; y < n; y++)
            rows[y] = new Row { Items = entries + y * capacity, Capacity = capacity };
        Point* path = (Point*)scratch.Alloc(n, sizeof(Point));
        Trace(scratch, rows, path, tough);
        for (int y = 0; y < n; y++)
            Rasterize(rows[y].Items, rows[y].Count, y, ragged.At(y));
    }

    // Each arm is strictly shorter than n/2, plus one shared origin.
    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed)]
    private void Trace(Scratch scratch, Row* rows, Point* path, float* tough)
    {
        float crit = p.CriticalWidth * scale, wander = p.Wander * Sqrt(scale);
        int years = p.Years;
        float mean = p.MeanLength * scale, maxOpening = p.MaxOpening * scale, maxDepth = p.MaxDepth;
        for (int year = 0; year < years; year++)
        {
            float s = InitialRadius + (1 - InitialRadius) * (year + 1) / years;
            for (int probe = 0; probe < n / 3; probe++)
            {
                int y = rng.Below(n);
                var row = rows[y];
                float x0 = 0, gap = 0;
                if (row.Count == 0)
                {
                    x0 = rng.NextFloat() * n;
                    gap = n;
                }
                else
                {
                    for (int i = 0; i < row.Count; i++)
                    {
                        float a = row.Items[i].X;
                        float g = row.Count == 1 ? n : Mod(row.Items[(i + 1) % row.Count].X - a);
                        if (g <= gap) continue;
                        x0 = a + g * rng.Range(.35f, .65f);
                        gap = g;
                    }
                    x0 = Mod(x0);
                }
                if (gap * s <= crit * tough[Field.Index((int)x0, y, n)]) continue;
                float budget = Max(mean * -Log(Max(rng.NextFloat(), 1e-4f)), 20 * scale);
                int first = n / 2, last = first;
                path[first] = new Point { Row = y, X = x0 };
                bool joinedDown = false, joinedUp = false;
                for (int dir = 1; dir >= -1; dir -= 2)
                {
                    float x = x0, drift = 0;
                    for (int step = 1; step <= budget && step < n / 2; step++)
                    {
                        int ry = Field.Wrap(y + dir * step, n);
                        if (InKnot(x, ry)) break;
                        var other = rows[ry];
                        drift = .9f * drift + wander * rng.Normal() * .2f;
                        int index = Field.Index((int)x, ry, n);
                        float gs = slope[index] * dir;
                        if (other.Count != 0)
                        {
                            int j = Partition(other, x, true);
                            float gl = Mod(x - other.Items[j == 0 ? other.Count - 1 : j - 1].X);
                            float gr = Mod(other.Items[j == other.Count ? 0 : j].X - x);
                            float g = other.Count == 1 ? n : gl + gr;
                            if (gl < 2 * scale || gr < 2 * scale)
                            {
                                if (dir > 0) joinedDown = true;
                                else joinedUp = true;
                                break;
                            }
                            if (g * s < .55f * crit * tough[index]) break;
                            x += Math.Clamp(drift + gs, -.5f, .5f);
                        }
                        else x += drift + gs;
                        x = Mod(x);
                        path[dir > 0 ? --first : ++last] = new Point { Row = ry, X = x };
                    }
                }

                float tip = Max(.18f * (last - first + 1), 6);
                float age = Math.Clamp((1 - s) / (1 - InitialRadius), 0, 1);
                float opening = maxOpening * Pow(age, .9f);
                float depth = maxDepth * (.12f + .88f * Pow(age, .8f));
                for (int j = first; j <= last; j++)
                {
                    float a = Smooth(0, joinedUp ? tip * .35f : tip, j - first);
                    float b = Smooth(0, joinedDown ? tip * .35f : tip, last - j);
                    float taper = Max(Min(a, b), .05f);
                    Row* dest = rows + path[j].Row;
                    float x = path[j].X;
                    dest->Insert(scratch, Partition(*dest, x, false), new Entry
                    {
                        X = x, Opening = Max(opening * Sqrt(taper), .7f * scale),
                        Depth = depth * taper, Youth = (s - InitialRadius) / (1 - InitialRadius)
                    });
                }
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Rasterize(Entry* row, int count, int y, float* ragged)
    {
        if (count == 0)
        {
            NativeMemory.Clear(furrow + y * n, (nuint)(n * sizeof(float)));
            NativeMemory.Clear(young + y * n, (nuint)(n * sizeof(float)));
            return;
        }
        int next = 0;
        for (int x = 0; x < n; x++)
        {
            float xf = x + .5f;
            while (next < count && row[next].X <= xf) next++;
            int l = next == 0 ? count - 1 : next - 1, r = next == count ? 0 : next;
            float gl = Mod(xf - row[l].X), gr = Mod(row[r].X - xf);
            float w = count == 1 ? n : gl + gr;
            float u = gl / Max(w, 1e-3f);
            float crown = .00008f * w * Pow(Max(Sin(PI * u), 0), .6f);
            float height = crown, fur = 0, youth = 0;
            float rag = .55f + .9f * Math.Clamp(.5f + .5f *
                ragged[x], 0, 1);
            for (int k = 0; k < 4; k++)
            {
                int j = k == 0 ? l : k == 1 ? r : k == 2 ? (l + count - 1) % count : (r + 1) % count;
                var e = row[j];
                float a = Mod(xf - e.X), d = Min(a, n - a);
                float o = e.Opening * rag;
                if (d >= o) continue;
                float t = 1 - d / o;
                float g = -e.Depth * Pow(t, .7f);
                if (g < height) height = g + crown * (1 - t);
                fur = Max(fur, t);
                youth = Max(youth, t * e.Youth);
            }
            int i = y * n + x;
            h[i] = height;
            furrow[i] = fur;
            young[i] = youth;
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void DrawKnot(Knot k)
    {
        int reach = (int)(1.8f * k.R) + 2;
        for (int dy = -reach; dy <= reach; dy++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            int px = Field.Wrap((int)k.X + dx, n), py = Field.Wrap((int)k.Y + dy, n);
            float fx = Delta(px + .5f - k.X), fy = Delta(py + .5f - k.Y);
            float r = Sqrt(Sq(fx) + Sq(fy * .8f)) / k.R;
            if (r > 1.8f) continue;
            int i = py * n + px;
            float ring = Exp(-Sq((r - .85f) / .32f)) + .35f * Exp(-Sq(r / 1.4f));
            float z = h[i] * Smooth(.5f, 1.1f, r) + .004f * ring;
            float rc = k.Cut ? .45f : .3f;
            if (r < rc)
            {
                float t = 1 - Smooth(.7f * rc, rc, r);
                core[i] = Max(core[i], t);
                if (k.Cut) wood[i] = .55f + .45f * (.5f + .5f * Sin(r * 30));
                float inner = k.Cut ? .004f * (.75f + .25f * k.Tilt * fx / k.R)
                    : -.004f * .9f * (1 - Sq(r / rc));
                z = z * (1 - t) + inner * t;
                furrow[i] = k.Cut ? furrow[i] * (1 - t) : Max(furrow[i], t);
            }
            h[i] = z;
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Fibres(float* wobble, NoiseRows fibre, NoiseRows movement, NoiseRows ridges, float amplitude)
    {
        for (int y = 0; y < n; y++)
        {
            float* f = fibre.At(y);
            float* r = amplitude == 0 ? null : ridges.At(y);
            movement.Fill(y, wobble + y * n);
            for (int x = 0; x < n; x++)
            {
                int i = y * n + x;
                float ridge = r == null ? 0 : 1 - 2 * Abs(r[x]);
                h[i] += .0006f * f[x] * (1 - .7f * furrow[i]) + .003f * wobble[i] + amplitude * ridge;
            }
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void Flakes(float* wobble, bool shard, MaskNoise mask)
    {
        int area = 0;
        float limit = shard ? .5f : .3f;
        for (int i = 0; i < n * n; i++) if (furrow[i] < limit) area++;
        int count = (int)((shard ? p.Shards : p.FlakeDensity) * area / 1000);
        for (int flake = 0; flake < count; flake++)
        {
            int cx = (int)(rng.NextFloat() * n), cy = (int)(rng.NextFloat() * n);
            int ci = Field.Index(cx, cy, n);
            if (shard ? furrow[ci] > .6f : furrow[ci] > .5f || core != null && core[ci] > 0) continue;

            float len = shard ? 90 * scale * rng.Range(.5f, 1.6f) : 62 * scale * rng.Range(.45f, 1.8f);
            float wid = (shard ? 18 : 15) * scale * rng.Range(.6f, 1.4f);
            if (shard) wid = Min(wid, len * .6f);
            float angle = shard ? Atan(slope[ci]) + .06f * rng.Normal() : .14f * rng.Normal() + .25f * wobble[ci];
            float sa = Sin(angle), ca = Cos(angle);
            float lift = shard ? .003f * rng.Range(.4f, 1.4f) : .002f * rng.Range(.4f, 1.3f);
            float tilt = shard ? rng.Range(-1, 1) : 0;
            float t0 = rng.Range(-.5f, .5f);
            float bottom = shard ? h[ci] - .3f * lift : h[ci];
            int rx = (int)(wid * .6f + len * (shard ? .5f : 1) * Abs(sa)) + 2;
            int ry = (int)(len * (shard ? .55f : .6f)) + 2;
            for (int dy = -ry; dy <= ry; dy++)
            for (int dx = -rx; dx <= rx; dx++)
            {
                float lx = dx * ca - dy * sa, ly = dx * sa + dy * ca;
                float v = ly / len + .5f;
                if (v < 0 || v > 1) continue;
                int px = Field.Wrap(cx + dx, n), py = Field.Wrap(cy + dy, n);
                float half;
                if (shard) half = .5f * wid * Pow(Sin(PI * Pow(v, 1.25f)), .85f);
                else
                {
                    float rag = 1 + .35f * mask.Sample(px / (float)n, py / (float)n);
                    half = .5f * wid * rag * Pow(Sin(PI * v), .35f);
                }
                if (Abs(lx) > half) continue;
                float a = lx / Max(half, 1e-3f), across = 1 - a * a;
                float z = shard
                    ? bottom + lift * (Pow(v, 1.3f) * Pow(across, .25f) + .7f * tilt * a * Sqrt(v))
                    : bottom + lift * Pow(v, 1.6f) * Sqrt(across) + .25f * lift * across;
                int i = py * n + px;
                if (z > h[i] && furrow[i] < (shard ? .8f : .7f))
                {
                    h[i] = z;
                    edge[i] = shard ? Max(edge[i], .5f * Sq(Sq(v)) * Max(1 - across, .3f))
                        : Pow(v, 3) * Math.Clamp(Max(1 - across, v - .8f), 0, 1) + .6f * Sq(Sq(v));
                    tone[i] = t0;
                }
            }
        }
    }

    private struct Lane { internal float Segments, Slant, Offset; }

    private void ScalesAndGrit(Scratch scratch)
    {
        int lanes = Math.Max(1, (int)Round(n / (26 * scale), MidpointRounding.AwayFromZero));
        Lane* layout = (Lane*)scratch.Alloc(lanes, sizeof(Lane));
        for (int li = 0; li < lanes; li++)
        {
            layout[li].Segments = Max(1, Round(n / (95 * scale * (.6f + .8f * Rng.Hash(li, 1, seed ^ 0x77A))),
                MidpointRounding.AwayFromZero));
            layout[li].Slant = (Rng.Hash(li, 3, seed ^ 0x77A) - .5f) * 1.6f;
            layout[li].Offset = Rng.Hash(li, 2, seed ^ 0x77A);
        }
        bool scales = p.ScaleLift > 0;
        var shift = scales ? new NoiseRows(scratch, n, 8, 3, .6f, seed ^ 0x51) : default;
        var warp = scales ? new NoiseRows(scratch, n, 32, 3, .6f, seed ^ 0x52) : default;
        var grit = new NoiseRows(scratch, n, 128, 3, .4f, seed ^ 0x9E);
        for (int y = 0; y < n; y++)
            ScaleRow(y, lanes, layout, scales ? shift.At(y) : null, scales ? warp.At(y) : null, grit.At(y));
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void ScaleRow(int y, int lanes, Lane* layout, float* shift, float* warp, float* grit)
    {
        float width = n / (float)lanes, v = y / (float)n, scaleLift = p.ScaleLift;
        for (int x = 0; x < n; x++)
        {
            int i = y * n + x;
            if (shift != null)
            {
                float off = 0;
                for (int j = 0; j < knotCount; j++)
                {
                    Knot knot = knots[j];
                    float dx = Delta(x - knot.X), dy = Delta(y - knot.Y);
                    float r2 = Max(dx * dx + dy * dy, 1);
                    off -= dx * Min(Sq(1.5f * knot.R) / r2, 1);
                }
                float xs = x + off + .45f * width * shift[x] + 6 * grain[i] * width;
                float lane = xs / width;
                float across = lane - Floor(lane);
                int li = Field.Wrap((int)Floor(lane), lanes);
                float segs = layout[li].Segments, slant = layout[li].Slant;
                float t = v * segs + layout[li].Offset + slant * (across - .5f) * width / n * segs * 4
                    + .35f * warp[x];
                float fr = t - Floor(t);
                int si = Field.Wrap((int)Floor(t), (int)segs);
                float r = Rng.Hash(li, si, seed ^ 0x5E6);
                float lift = scaleLift * (.3f + 1.2f * r);
                float side = Min(Min(across, 1 - across) * width, 99);
                float open = Rng.Hash(li, si * 31 + (int)(fr * 3), seed ^ 0x5EA);
                float seam = (1 - Smooth(0, (.5f + 1.8f * open) * scale, side)) * Smooth(.35f, .6f, open);
                float ht = lift * Pow(fr, 2.2f) + .6f * scaleLift * r - scaleLift * .9f * seam;
                float k = (1 - Smooth(.2f, .8f, furrow[i])) * (1 - (core == null ? 0 : core[i]));
                h[i] += ht * k;
                edge[i] = Max(edge[i], .2f * (Pow(fr, 6) * (.5f + r)) * k);
                furrow[i] = Max(furrow[i], .45f * seam * k);
            }
            h[i] += .0005f * grit[x];
        }
    }

    private struct MossRow
    {
        internal float* Wobble, Damp, Colonies, Fine, Color;
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private float Moss(int x, int y, float f, float cavity, float center, MossRow row, float amount)
    {
        float u = x / (float)n;
        float wobble = .9f * row.Wobble[x];
        float band = .5f + .5f * Sin(Tau * (2 * u + wobble));
        float wet = Smooth(.35f, .95f, band) * (.6f + .4f * (.5f + .5f * row.Damp[x]));
        for (int j = 0; j < knotCount; j++)
        {
            Knot knot = knots[j];
            float dx = Delta(x - knot.X), dy = Delta(y - knot.Y);
            float r = Sqrt(dx * dx + dy * dy) / knot.R;
            float around = Exp(-Sq((r - 1.1f) / .45f));
            float width = knot.R * (.7f + dy / (5 * knot.R));
            float plume = dy > 0 ? Exp(-Sq(dx / width)) * Exp(-dy / (9 * knot.R)) : 0;
            wet = Max(wet, Max(around, plume));
        }
        float crevice = Max(Smooth(.2f, .8f, f), Smooth(0, -.002f, cavity));
        float colonies = .5f + .5f * row.Colonies[x];
        float fine = .5f + .5f * row.Fine[x];
        float w = wet * (.7f + .3f * crevice) * (.75f + .5f * fine) + .25f * colonies * crevice + .1f * colonies;
        float t = 1.05f - .75f * amount;
        return Smooth(t, t + .15f, w) * Min(amount * 8, 1) * (1 - .85f * center);
    }

    private void Color(Scratch scratch, float* ao, float* cav)
    {
        var mottle = new NoiseRows(scratch, n, 8, 5, .6f, seed ^ 0xC0);
        float moss = p.Moss;
        if (moss == 0)
        {
            for (int y = 0; y < n; y++) ColorRow(y, ao, cav, mottle.At(y), default, 0);
            return;
        }
        var wobble = new NoiseRows(scratch, n, 2, 3, .6f, seed ^ 0x5F10);
        var damp = new NoiseRows(scratch, n, 3, 3, .6f, seed ^ 0x5F11);
        var colonies = new NoiseRows(scratch, n, 6, 4, .6f, seed ^ 0x3056);
        var fine = new NoiseRows(scratch, n, 24, 3, .6f, seed ^ 0x3057);
        var color = new NoiseRows(scratch, n, 48, 3, .6f, seed ^ 0x3055);
        for (int y = 0; y < n; y++)
        {
            var row = new MossRow { Wobble = wobble.At(y), Damp = damp.At(y), Colonies = colonies.At(y),
                Fine = fine.At(y), Color = color.At(y) };
            ColorRow(y, ao, cav, mottle.At(y), row, moss);
        }
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    private void ColorRow(int y, float* ao, float* cav, float* mottles, MossRow row, float amount)
    {
        var inner = new Rgb(.110f, .045f, .024f);
        var rim = new Rgb(.095f, .072f, .056f);
        var cut = new Rgb(.32f, .25f, .16f);
        Rgb face = p.Face, dark = p.Furrow, mossColor = p.MossColor;
        float cavityScale = .15f * p.MaxDepth, cap = p.Shards > 0 ? .3f : 1;
        for (int x = 0; x < n; x++)
        {
            int i = y * n + x;
            float f = furrow[i], center = core == null ? 0 : core[i], ring = wood == null ? 0 : wood[i];
            float mottle = mottles[x];
            var c = Rgb.Lerp(face, dark, Smooth(.35f, .95f, f));
            c = Rgb.Lerp(c, inner, Math.Clamp(young[i] * 1.6f, 0, 1) * Smooth(.1f, .6f, f));
            c = Rgb.Lerp(c, rim, .2f * Math.Clamp(edge[i], 0, 1));
            float cv = Math.Clamp(cav[i] / cavityScale, -1, cap);
            float m = Max(1 + .28f * mottle + .25f * tone[i] + .35f * cv, .15f) * (.35f + .65f * ao[i]);
            var a = new Rgb(c.R * m, c.G * m, c.B * m * (1 - .05f * mottle));
            if (ring > 0) a = Rgb.Lerp(a, cut * ring * (.8f + .2f * mottle), center);
            float moss = amount == 0 ? 0 : Moss(x, y, f, cav[i], center, row, amount);
            if (moss > 0)
            {
                float g = .75f + .5f * (.5f + .5f * row.Color[x]);
                a = Rgb.Lerp(a, mossColor * g * (.55f + .45f * ao[i]), moss);
            }
            a.Write(rgb, i);
            tone[i] = Math.Clamp(.80f + .12f * f - .06f * edge[i] + .04f * mottle
                + .08f * moss - .1f * center * (ring > 0 ? 1 : 0), 0, 1);
        }
    }
}
