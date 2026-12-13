namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// While a climber is tied, the rope team's pitons move only by hand: a climber places them
/// and takes them back. That climber's Climbot does not collect them, hand them over at the
/// ledge, or refill the bag. Untied, Climbot works as it does in solo.
/// </summary>
internal static class PitonReturn
{
    /// <summary>
    /// Climbot stands down once the session's piton rules are on and only while its climber
    /// is tied. <paramref name="teamPitonRules"/> stays on through a wall untie and camp.
    /// </summary>
    internal static bool ClimbotStandsDown(bool teamPitonRules, bool tied) => teamPitonRules && tied;

    /// <summary>The bot's hand-over waits until the pitch rules drop.</summary>
    internal static bool AllowsHandover(bool pitchInForce) => !pitchInForce;

    /// <summary>Cairn's own collection runs only outside the pitch rules.</summary>
    internal static bool AllowsPocket(bool pitchInForce) => !pitchInForce;

    /// <summary>Cairn's own refill waits until the pitch rules drop.</summary>
    internal static bool AllowsNativeRefill(bool pitchInForce) => !pitchInForce;
}
