using System.Collections.Generic;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// The neighbours' last reported poses, and the untie that still owes someone a fall.
/// A pose arrives on the rope.fall-state stream. A missed packet is replaced by the next.
/// </summary>
internal static class PartnerFallSession
{
    private static readonly Dictionary<int, PartnerPose> Poses = new();

    internal static bool BraceLatched { get; set; }

    internal static bool DropPending { get; private set; }

    internal static void Remember(int playerId, PartnerPose pose) => Poses[playerId] = pose;

    internal static PartnerPose PoseOf(int playerId)
        => Poses.TryGetValue(playerId, out var pose) ? pose : PartnerPose.OnGround;

    internal static void Forget(int playerId) => Poses.Remove(playerId);

    internal static void ForgetNeighbours()
    {
        Poses.Clear();
        BraceLatched = false;
    }

    internal static void ArmDrop() => DropPending = true;

    internal static void CompleteDrop() => DropPending = false;

    internal static void Reset()
    {
        Poses.Clear();
        BraceLatched = false;
        DropPending = false;
    }
}
