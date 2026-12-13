using System;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// What the other climber is doing on the rope. Hanging is a fall, a dangle in the air,
/// or off belay. Hanging on a hold is still climbing.
/// </summary>
internal enum PartnerPose : byte
{
    OnGround = 0,
    Climbing = 1,
    Hanging = 2,
    Down = 3,
}

/// <summary>Whether this climber locks, or spends grip, while the partner hangs.</summary>
internal readonly struct PartnerHold
{
    internal PartnerHold(bool brace, bool latched, bool drain)
    {
        Brace = brace;
        Latched = latched;
        Drain = drain;
    }

    /// <summary>The follower is locked in place. Their own off belay does not count.</summary>
    internal bool Brace { get; }

    /// <summary>The brace stays through a landing until the leader climbs again.</summary>
    internal bool Latched { get; }

    /// <summary>The leader is holding the follower's weight.</summary>
    internal bool Drain { get; }
}

/// <summary>What an untie does to a hanging climber, and to the upper climber's grip.</summary>
internal readonly struct PartnerUntie
{
    internal PartnerUntie(bool dropLocal, bool refillGrip)
    {
        DropLocal = dropLocal;
        RefillGrip = refillGrip;
    }

    /// <summary>This climber was hanging, so the untie drops them.</summary>
    internal bool DropLocal { get; }

    /// <summary>The upper climber cut the one below loose and gets a full grip back.</summary>
    internal bool RefillGrip { get; }
}

/// <summary>
/// The rope-team answer when a neighbour on the rope comes off the wall, dangles on the
/// rope, hangs in the air, or sits off belay. A hang on a hold does not count. Here the
/// "leader" is the upper climber of one tie and the "follower" the lower one. The lower
/// climber braces while the upper one is hanging, and lets go when they stand or walk.
/// The upper climber's grip empties while the lower one hangs. An untie drops whoever is
/// hanging. Only the upper climber's cut fills their grip. A segment without a piton
/// still uses Cairn's own unsecured fall, elsewhere.
/// </summary>
internal static class PartnerFallPenalty
{
    /// <summary>A full grip is gone after this many seconds of holding the follower.</summary>
    internal const float FullGripSeconds = 3f;

    internal static PartnerPose Classify(bool dead, bool falling, bool offBelay, string moduleName, bool voidHang = false)
    {
        if (dead) return PartnerPose.Down;
        if (offBelay || IsOffBelayModule(moduleName)) return PartnerPose.Hanging;
        if (falling || IsFallModule(moduleName)) return PartnerPose.Hanging;
        if (IsSuspendedOnRope(moduleName) || voidHang) return PartnerPose.Hanging;
        var module = ClimbModulePolicy.Classify(moduleName);
        if (module is ClimbModuleKind.Wall or ClimbModuleKind.Mantling or ClimbModuleKind.GetUpFromClimb)
            return PartnerPose.Climbing;
        return PartnerPose.OnGround;
    }

    internal static PartnerHold Tick(
        bool linked,
        bool leaderLeft,
        bool localIsLeader,
        bool selfFalling,
        bool selfOffBelay,
        bool selfDown,
        PartnerPose partner,
        bool wasLatched)
    {
        if (!linked || leaderLeft || selfDown)
            return new PartnerHold(false, false, false);

        var latched = wasLatched;
        if (localIsLeader || selfFalling)
            latched = false;
        else if (partner == PartnerPose.Hanging)
            latched = true;
        else if (partner is PartnerPose.Climbing or PartnerPose.Down or PartnerPose.OnGround)
            latched = false;

        var brace = latched && !selfOffBelay;
        var drain = localIsLeader && !selfFalling && partner == PartnerPose.Hanging;
        return new PartnerHold(brace, latched, drain);
    }

    internal static PartnerUntie Untie(bool localIsLeader, bool localUntied, bool localHanging, bool partnerHanging)
    {
        var refill = localIsLeader && localUntied && partnerHanging;
        return new PartnerUntie(localHanging, refill);
    }

    /// <summary>A rappel, an abseil, or a rope hang. A hold on the wall is not this.</summary>
    internal static bool IsSuspendedOnRope(string moduleName)
        => moduleName != null
           && (moduleName.Contains("Rappel", StringComparison.Ordinal)
               || moduleName.Contains("Abseil", StringComparison.Ordinal)
               || moduleName.Contains("RopeAscending", StringComparison.Ordinal)
               || moduleName.Contains("RopeHang", StringComparison.Ordinal));

    /// <summary>Cairn's own unsecured fall. A secured catch and a rope hang still need a drop.</summary>
    internal static bool IsUnsecuredFallModule(string moduleName)
        => moduleName != null
           && moduleName.Contains("Falling", StringComparison.Ordinal)
           && !moduleName.Contains("Secured", StringComparison.Ordinal);

    private static bool IsOffBelayModule(string moduleName)
        => moduleName != null && moduleName.Contains("OffBelay", StringComparison.Ordinal);

    private static bool IsFallModule(string moduleName)
        => moduleName != null
           && (moduleName.Contains("SecuredFalling", StringComparison.Ordinal)
               || moduleName.Contains("Falling", StringComparison.Ordinal));
}
