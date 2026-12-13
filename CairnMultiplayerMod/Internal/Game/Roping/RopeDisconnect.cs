using System;
using System.Collections.Generic;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// A climber has gone, or this session is ending. Each tie with them ends. The callback
/// runs while the tie is still up, so a hanging climber can be dropped before the rope is
/// taken down.
/// </summary>
internal static class RopeDisconnect
{
    /// <summary>
    /// End the tie with this one climber. Returns false when they were not tied to this one.
    /// A hang arms the drop before the link is removed.
    /// </summary>
    internal static bool Untie(int localId, int otherId, bool localHanging, Action whileTied)
    {
        if (localId <= 0 || otherId <= 0 || !RopeLinkState.IsLinked(localId, otherId)) return false;
        if (localHanging)
            PartnerFallSession.ArmDrop();
        whileTied?.Invoke();
        RopeLinkState.Apply(otherId, localId, false);
        return true;
    }

    /// <summary>
    /// Untie every neighbour, then release the rope. The release is last so a hang
    /// still has a rope to leave.
    /// </summary>
    internal static void EndSession(
        int localId,
        IReadOnlyList<int> neighbours,
        bool localHanging,
        Action<int> whileTied,
        Action releaseRope)
    {
        if (neighbours != null)
        {
            for (var i = 0; i < neighbours.Count; i++)
            {
                var neighbour = neighbours[i];
                Untie(localId, neighbour, localHanging, () => whileTied?.Invoke(neighbour));
            }
        }

        releaseRope?.Invoke();
    }
}
