namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>What Climbot takes back once its climber is untied.</summary>
internal enum ClimbotReturn : byte
{
    /// <summary>The climber is falling, hanging or down. Try again later.</summary>
    NotYet = 0,

    /// <summary>Climbot is with its climber on the ground and has nothing to collect.</summary>
    Nothing = 1,

    /// <summary>Climbot belays the climber on the wall through the pitons left there.</summary>
    Belay = 2,

    /// <summary>The climber is off the wall: Climbot holds the pitons and waits for the recall.</summary>
    BelayAndWaitForRecall = 3,
}

/// <summary>
/// Climbot stood aside while its climber was tied, and missed every move the climber made.
/// Untied, it picks up where a solo climb would be: belaying a climber on the wall, or
/// waiting for the recall once the climber has stepped off, as long as pitons are left up
/// there or Climbot was not already beside them.
/// </summary>
internal static class ClimbotReturnPolicy
{
    internal static ClimbotReturn Decide(ClimberFooting footing, bool dropPending, bool pitonsPlaced, bool climbotIdle)
    {
        if (dropPending) return ClimbotReturn.NotYet;
        return footing switch
        {
            ClimberFooting.Wall => ClimbotReturn.Belay,
            ClimberFooting.Ground when pitonsPlaced || !climbotIdle => ClimbotReturn.BelayAndWaitForRecall,
            ClimberFooting.Ground => ClimbotReturn.Nothing,
            _ => ClimbotReturn.NotYet,
        };
    }
}
