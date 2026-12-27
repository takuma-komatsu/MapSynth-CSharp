// SPDX-License-Identifier: MPL-2.0
// Derived from xirtus/Mapsynth. See NOTICE.md and LICENSE.
using System;

namespace Dn2Cpp.Runtime;

// dn2cpp recognizes this subset by full metadata name. No runtime dependency.
internal enum HotPathOptimizationLevel { Default = 0, Speed = 1 }

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, Inherited = false)]
internal sealed class HotPathAttribute : Attribute
{
    public HotPathOptimizationLevel OptimizationLevel { get; set; }
    public bool NoAlloc { get; set; }
    public bool NoAlias { get; set; }
    public bool SkipBoundsChecks { get; set; }
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, Inherited = false)]
internal sealed class ForceInliningAttribute : Attribute { }
