// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using System.Runtime.CompilerServices;
using Dn2Cpp.Runtime;

namespace MapSynth;

public struct Rng
{
    private const ulong Step = 0x9E3779B97F4A7C15UL;
    private ulong state;

    public Rng(ulong seed) => state = seed ^ Step;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong NextUInt64()
    {
        unchecked
        {
            ulong z = state += Step;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float NextFloat() => (int)(NextUInt64() >> 40) * (1f / 16777216f);
    public float Range(float min, float max) => min + (max - min) * NextFloat();
    public int Below(int n) => (int)(NextUInt64() % (ulong)Math.Max(1, n));
    public bool Chance(float p) => NextFloat() < p;

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Normal()
    {
        float u = MathF.Max(NextFloat(), 1e-7f);
        return MathF.Sqrt(-2f * MathF.Log(u)) * MathF.Cos(MathF.Tau * NextFloat());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Hash2(int x, int y, uint seed)
    {
        unchecked
        {
            uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ seed * 0xCB1AB31Fu;
            h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
            h = (h ^ (h >> 12)) * 0x297A2D39u;
            return h ^ (h >> 15);
        }
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Hash(int x, int y, uint seed) => (int)(Hash2(x, y, seed) >> 8) * (1f / 16777216f);
}
