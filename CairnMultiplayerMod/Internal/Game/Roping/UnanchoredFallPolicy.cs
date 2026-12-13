namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>Where a climber stands, read from the pawn state Cairn sends to the other machines.</summary>
internal enum ClimberFooting : byte
{
    /// <summary>Falling, hanging on the rope, dead, or not known yet.</summary>
    Unsteady = 0,
    Wall = 1,
    Ground = 2,
}

/// <summary>What a neighbour's fall does to this climber.</summary>
internal enum UnanchoredFall : byte
{
    None = 0,

    /// <summary>Cairn's unsecured fall takes this climber off the wall.</summary>
    OffTheWall = 1,

    /// <summary>Cairn's fall from standing: the climber goes down on the ground and gets up again.</summary>
    OffTheirFeet = 2,
}

/// <summary>
/// A neighbour starts to fall. A piton between the two climbers holds, and nothing follows.
/// Without one, the fall takes this climber too: off the wall, or off their feet on the
/// ground. Only a neighbour who came off the wall pulls a climber on the ground over, so a
/// hop down a ledge pulls nobody.
/// </summary>
internal static class UnanchoredFallPolicy
{
    internal static UnanchoredFall React(bool segmentHasPitons, ClimberFooting local, bool neighbourCameOffWall)
    {
        if (segmentHasPitons) return UnanchoredFall.None;
        if (local != ClimberFooting.Ground) return UnanchoredFall.OffTheWall;
        return neighbourCameOffWall ? UnanchoredFall.OffTheirFeet : UnanchoredFall.None;
    }
}
