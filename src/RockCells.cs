// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using Dn2Cpp.Runtime;

namespace MapSynth;

// The rock kernel queries two small, fixed Worley grids for the entire tile.
// Hash wrapped indices, but store *unwrapped* feature positions, including
// a border for the domain warp and the 5 x 5 nearest-neighbor search.
internal readonly unsafe struct RockCells
{
#if !MAPSYNTH_BASELINE
    private struct Feature { internal float X, Y; internal uint Id; }
#endif

    private readonly int period, width;
    private readonly float jitter;
    private readonly uint seed;
#if !MAPSYNTH_BASELINE
    private readonly Feature* grid;
#endif

    internal RockCells(Scratch scratch, int period, float jitter, uint seed)
    {
        this.period = period;
        this.jitter = jitter;
        this.seed = seed;
        width = period + 8;
#if !MAPSYNTH_BASELINE
        if (period > 64) { grid = null; return; }
        grid = (Feature*)scratch.Alloc(width * width, sizeof(Feature));
        for (int y = 0; y < width; y++)
        for (int x = 0; x < width; x++)
        {
            int wx = Field.Wrap(x - 4, period), wy = Field.Wrap(y - 4, period);
            grid[y * width + x] = new Feature
            {
                X = x - 4 + .5f + jitter * (Rng.Hash(wx, wy, seed) - .5f),
                Y = y - 4 + .5f + jitter * (Rng.Hash(wx, wy, seed ^ 0x5bd1) - .5f),
                Id = Rng.Hash2(wx, wy, seed ^ 0x1234)
            };
        }
#endif
    }

    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true)]
    internal Noise.Cell Sample(float x, float y)
    {
#if MAPSYNTH_BASELINE
        return Noise.Search(x, y, period, period, 1, 1, jitter, seed);
#else
        int left = (int)MathF.Floor(x) + 2, top = (int)MathF.Floor(y) + 2;
        if (grid == null || left < 0 || top < 0 || left > width - 5 || top > width - 5)
            return Noise.Search(x, y, period, period, 1, 1, jitter, seed);

        var best = new Noise.Cell { F1 = float.MaxValue, F2 = float.MaxValue };
        for (int j = top; j < top + 5; j++)
        {
            Feature* row = grid + j * width + left;
            for (int i = 0; i < 5; i++)
            {
                float dx = x - row[i].X, dy = y - row[i].Y;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < best.F1)
                {
                    best.F2 = best.F1;
                    best.F1 = d;
                    best.Id = row[i].Id;
                    best.Dx = dx;
                    best.Dy = dy;
                }
                else if (d < best.F2) best.F2 = d;
            }
        }
        return best;
#endif
    }
}
