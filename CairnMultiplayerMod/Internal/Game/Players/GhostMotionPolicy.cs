namespace CairnMultiplayerMod.Internal.Game.Players;

/// <summary>
/// When another climber's ghost stops gliding to its next pose and goes straight there.
/// Cairn's lerp glides a ghost across any jump, so after a teleport the other players saw it
/// slide the whole way, through rock if need be.
/// </summary>
internal static class GhostMotionPolicy
{
    /// <summary>
    /// Further than a climber goes between two poses, in metres: poses come 30 times a
    /// second, so this is 90 m/s, well beyond a fall. A fall whose poses arrive late can
    /// still jump, which hardly shows at that speed.
    /// </summary>
    internal const float TeleportJumpMeters = 3f;

    internal static bool IsTeleport(float jumpMeters) => jumpMeters > TeleportJumpMeters;
}
