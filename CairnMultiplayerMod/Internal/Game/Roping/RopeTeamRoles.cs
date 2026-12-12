using System;
using CairnMultiplayer.Shared;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// The local climber's place on their rope, and whether the Rope Team piton rules are on.
/// The rope controller refreshes the role from the climbers' heights every frame of play.
/// </summary>
internal static class RopeTeamRoles
{
    private static Func<bool> _inRopeTeam = () => false;

    /// <summary>
    /// A tie has been made in this session. A wall untie and camp leave this set; leaving
    /// the session clears it. Piton copies, Climbot's recovery and the placement rule
    /// follow this, not the live tie.
    /// </summary>
    internal static bool RulesArmed { get; private set; }

    internal static RopeRole LocalRole { get; private set; }

    /// <summary>Who this client is. Kept after the socket resets, so a teardown still knows.</summary>
    internal static int LocalPlayerId { get; private set; }

    internal static bool InRopeTeam => _inRopeTeam();

    internal static bool AllowsPlacement => !InRopeTeam || !RulesArmed || RopeChainRules.MayPlace(LocalRole);

    internal static bool AllowsTake => RopeChainRules.MayTake(LocalRole);

    internal static void Bind(Func<bool> inRopeTeam)
        => _inRopeTeam = inRopeTeam ?? throw new ArgumentNullException(nameof(inRopeTeam));

    internal static void SetLocalPlayer(int playerId)
    {
        if (playerId > 0) LocalPlayerId = playerId;
    }

    internal static void Arm() => RulesArmed = true;

    /// <summary>The session ending. A wall untie and camp do not call this.</summary>
    internal static void Disarm()
    {
        RulesArmed = false;
        LocalRole = RopeRole.Free;
    }

    internal static void SetRole(RopeRole role) => LocalRole = role;
}
