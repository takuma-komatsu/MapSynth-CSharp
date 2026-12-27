// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System.Runtime.CompilerServices;
using Dn2Cpp.Runtime;

namespace MapSynth;

public readonly struct Rgb
{
    public readonly float R, G, B;
    public Rgb(float r, float g, float b) { R = r; G = g; B = b; }
    internal float Luma => .2126f * R + .7152f * G + .0722f * B;

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static unsafe Rgb Read(float* data, int i)
    {
        int k = 3 * i;
        return new Rgb(data[k], data[k + 1], data[k + 2]);
    }

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal unsafe void Write(float* data, int i)
    {
        int k = 3 * i;
        data[k] = R;
        data[k + 1] = G;
        data[k + 2] = B;
    }

    public static Rgb operator *(Rgb a, float t) => new(a.R * t, a.G * t, a.B * t);
    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Rgb Lerp(Rgb a, Rgb b, float t) => new(
        Noise.Lerp(a.R, b.R, t), Noise.Lerp(a.G, b.G, t), Noise.Lerp(a.B, b.B, t));
}
