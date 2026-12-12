#nullable enable
using System;
using System.Collections.Generic;
using CairnMultiplayer.Shared;

namespace CairnMultiplayerMod.Internal.Networking.Authoritative;

internal static class RopeRequests
{
    /// <summary>L ties the rope only when the two climbers are at most this far apart.</summary>
    internal const float LinkRangeMeters = 1f;

    internal static bool WithinLinkRange(float ax, float ay, float az, float bx, float by, float bz)
    {
        var dx = ax - bx;
        var dy = ay - by;
        var dz = az - bz;
        var distanceSquared = dx * dx + dy * dy + dz * dz;
        return float.IsFinite(distanceSquared)
            && distanceSquared <= LinkRangeMeters * LinkRangeMeters;
    }

    /// <summary>
    /// Checks a tie or untie between <paramref name="source"/> and <paramref name="target"/>
    /// and gives the segment it applies to: <paramref name="owner"/> carries the rope,
    /// <paramref name="next"/> is tied behind them. An untie names an existing segment in
    /// either direction, and only one of its two climbers may ask for it.
    /// </summary>
    internal static bool TryResolve(int source, int target, bool clip,
        IReadOnlyList<(int Owner, int Next)> links, Func<int, bool> isAdmitted, out int owner, out int next)
    {
        owner = 0;
        next = 0;
        if (source <= 0 || target <= 0 || source == target || !isAdmitted(source)) return false;
        if (clip)
            return isAdmitted(target)
                && RopeChainRules.TryLink(source, target, links, out owner, out next) == RopeLinkRefusal.None;

        for (var i = 0; i < links.Count; i++)
        {
            var (a, b) = links[i];
            if ((a != source || b != target) && (a != target || b != source)) continue;
            owner = a;
            next = b;
            return true;
        }

        return false;
    }
}
