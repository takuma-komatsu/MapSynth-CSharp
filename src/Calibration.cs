// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;
using System.Runtime.CompilerServices;
using Dn2Cpp.Runtime;

namespace MapSynth;

public sealed class Calibration
{
    private readonly float[] luminance, roughness;
    private readonly float saturation;
    private readonly Rgb gain;

    private Calibration(float[] luminance, float saturation, Rgb gain, float[] roughness)
    {
        this.luminance = luminance;
        this.saturation = saturation;
        this.gain = gain;
        this.roughness = roughness;
    }

    public static Calibration Shipped(string name) => name switch
    {
        "bark" => Bark,
        "rock_face" => RockFace,
        "forest_floor" => ForestFloor,
        "mud_leaves" => MudLeaves,
        _ => throw new ArgumentException("No shipped calibration.", nameof(name))
    };

    [ForceInlining, MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static unsafe float Map(float* curve, float v)
    {
        if (v <= curve[0]) return curve[17];
        if (!(v <= curve[16])) return curve[33];
        // Lower bound on the 16 remaining knots. Keep the original division
        // and choose the segment ending at v on an exact knot.
        int lo = v <= curve[8] ? 0 : 8;
        if (v > curve[lo + 4]) lo += 4;
        if (v > curve[lo + 2]) lo += 2;
        if (v > curve[lo + 1]) lo++;
        float t = (v - curve[lo]) / (curve[lo + 1] - curve[lo]);
        return Noise.Lerp(curve[17 + lo], curve[18 + lo], t);
    }

    public unsafe void Apply(Material material)
    {
        fixed (float* rgb = material.Albedo, rough = material.Roughness, l = luminance, r = roughness)
            ApplyCurves(rgb, rough, material.Height.Length, l, r, saturation, gain);
    }

    // Private curves are distinct 34-float constants. Material owns two
    // independent arrays for the RGB and roughness planes.
    [HotPath(OptimizationLevel = HotPathOptimizationLevel.Speed, NoAlloc = true, NoAlias = true)]
    private static unsafe void ApplyCurves(float* rgb, float* rough, int count, float* luminance,
        float* roughness, float saturation, Rgb gain)
    {
        for (int i = 0; i < count; i++)
        {
            float* c = rgb + 3 * i;
            float l = MathF.Max(.2126f * c[0] + .7152f * c[1] + .0722f * c[2], 1e-6f);
            float k = Map(luminance, l) / l;
            float lk = l * k;
            c[0] = Math.Clamp((lk + saturation * (c[0] * k - lk)) * gain.R, 0, 1);
            c[1] = Math.Clamp((lk + saturation * (c[1] * k - lk)) * gain.G, 0, 1);
            c[2] = Math.Clamp((lk + saturation * (c[2] * k - lk)) * gain.B, 0, 1);
            rough[i] = Math.Clamp(Map(roughness, rough[i]), 0, 1);
        }
    }

    // Each fits/*.calib curve stores 17 input knots followed by 17 outputs.
    private static readonly Calibration Bark = new(
        new float[]
        {
            0.008392f, 0.019257f, 0.023877f, 0.028033f, 0.031643f, 0.036144f, 0.042002f, 0.047256f, 0.051912f,
            0.056305f, 0.060742f, 0.065002f, 0.068474f, 0.071259f, 0.073931f, 0.077253f, 0.093748f,
            0.003240f, 0.022804f, 0.025956f, 0.028456f, 0.030365f, 0.032525f, 0.033951f, 0.035767f, 0.037771f,
            0.039716f, 0.041948f, 0.044660f, 0.047641f, 0.051981f, 0.057092f, 0.066247f, 0.336316f,
        },
        0.99880946f, new Rgb(0.9908225f, 0.98763204f, 0.9797356f),
        new float[]
        {
            0.693300f, 0.770858f, 0.782202f, 0.787424f, 0.790543f, 0.793032f, 0.795235f, 0.797268f, 0.799267f,
            0.801494f, 0.804353f, 0.808893f, 0.821079f, 0.840670f, 0.863426f, 0.894307f, 0.939485f,
            0.686275f, 0.749020f, 0.752941f, 0.752942f, 0.756863f, 0.756864f, 0.756865f, 0.760784f, 0.760785f,
            0.760786f, 0.764706f, 0.764707f, 0.764708f, 0.768627f, 0.768628f, 0.772549f, 0.796078f,
        });

    private static readonly Calibration RockFace = new(
        new float[]
        {
            0.017849f, 0.043853f, 0.048966f, 0.051712f, 0.055120f, 0.058201f, 0.060967f, 0.063598f, 0.066182f,
            0.068765f, 0.071482f, 0.074437f, 0.077748f, 0.081041f, 0.083419f, 0.086614f, 0.278382f,
            0.001672f, 0.030255f, 0.036510f, 0.041693f, 0.046553f, 0.051047f, 0.055335f, 0.059588f, 0.064446f,
            0.068644f, 0.074081f, 0.079828f, 0.086265f, 0.094774f, 0.106639f, 0.132651f, 0.797655f,
        },
        0.9929811f, new Rgb(0.9842272f, 0.97686154f, 0.96669847f),
        new float[]
        {
            0.600000f, 0.755313f, 0.783418f, 0.789097f, 0.796358f, 0.803905f, 0.809091f, 0.812383f, 0.814721f,
            0.816690f, 0.818490f, 0.820222f, 0.822121f, 0.824281f, 0.827049f, 0.831843f, 0.850000f,
            0.752941f, 0.929412f, 0.937255f, 0.941176f, 0.945098f, 0.949020f, 0.952941f, 0.956863f, 0.960784f,
            0.960785f, 0.964706f, 0.968627f, 0.968628f, 0.972549f, 0.976471f, 0.984314f, 1.000000f,
        });

    private static readonly Calibration ForestFloor = new(
        new float[]
        {
            0.014372f, 0.139415f, 0.144635f, 0.147896f, 0.150690f, 0.154161f, 0.183514f, 0.202016f, 0.216169f,
            0.228663f, 0.240089f, 0.251148f, 0.262614f, 0.275284f, 0.292056f, 0.323113f, 0.700432f,
            0.028413f, 0.154961f, 0.175181f, 0.188527f, 0.199582f, 0.209252f, 0.218577f, 0.227803f, 0.237232f,
            0.247365f, 0.258380f, 0.270770f, 0.285486f, 0.303859f, 0.328960f, 0.370465f, 0.865508f,
        },
        0.97003835f, new Rgb(1.0252069f, 0.9922784f, 0.98835045f),
        new float[]
        {
            0.550000f, 0.600000f, 0.600001f, 0.600002f, 0.600003f, 0.600004f, 0.600005f, 0.600006f, 0.603176f,
            0.673432f, 0.700000f, 0.706364f, 0.930987f, 0.947472f, 0.950000f, 0.950001f, 0.950002f,
            0.882353f, 0.905882f, 0.909804f, 0.909805f, 0.913725f, 0.913727f, 0.917647f, 0.921569f, 0.925490f,
            0.929412f, 0.937255f, 0.949020f, 0.956863f, 0.968627f, 0.980392f, 0.992157f, 1.000000f,
        });

    private static readonly Calibration MudLeaves = new(
        new float[]
        {
            0.007159f, 0.088626f, 0.093059f, 0.095506f, 0.097354f, 0.098854f, 0.100136f, 0.101271f, 0.102324f,
            0.128339f, 0.156760f, 0.170875f, 0.182149f, 0.193197f, 0.206936f, 0.226158f, 0.367881f,
            0.005766f, 0.038968f, 0.048541f, 0.055650f, 0.061719f, 0.067435f, 0.073003f, 0.078667f, 0.084630f,
            0.091417f, 0.099278f, 0.109572f, 0.124231f, 0.144736f, 0.173276f, 0.221672f, 0.580097f,
        },
        1.0227511f, new Rgb(1.0160747f, 0.9909088f, 1.1785742f),
        new float[]
        {
            0.450005f, 0.461097f, 0.471946f, 0.483249f, 0.494049f, 0.504543f, 0.539336f, 0.600000f, 0.773037f,
            0.790111f, 0.796769f, 0.799619f, 0.800000f, 0.800001f, 0.800002f, 0.800003f, 0.900000f,
            0.666667f, 0.850980f, 0.878431f, 0.894118f, 0.905882f, 0.913725f, 0.921569f, 0.925490f, 0.929412f,
            0.933333f, 0.937255f, 0.941176f, 0.945098f, 0.949020f, 0.952941f, 0.960784f, 0.992157f,
        });
}
