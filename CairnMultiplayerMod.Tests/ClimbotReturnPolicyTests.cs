using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class ClimbotReturnPolicyTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void ClimbotBelaysAClimberOnTheWall(bool pitonsPlaced, bool climbotIdle)
        => Assert.Equal(ClimbotReturn.Belay,
            ClimbotReturnPolicy.Decide(ClimberFooting.Wall, false, pitonsPlaced, climbotIdle));

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void OffTheWallClimbotHoldsThePitonsAndWaitsForTheRecall(bool pitonsPlaced, bool climbotIdle)
        => Assert.Equal(ClimbotReturn.BelayAndWaitForRecall,
            ClimbotReturnPolicy.Decide(ClimberFooting.Ground, false, pitonsPlaced, climbotIdle));

    [Fact]
    public void AnIdleClimbotOnTheGroundWithNothingToCollectStaysAsItIs()
        => Assert.Equal(ClimbotReturn.Nothing,
            ClimbotReturnPolicy.Decide(ClimberFooting.Ground, false, false, true));

    [Fact]
    public void AFallingClimberOrAPendingDropWaits()
    {
        Assert.Equal(ClimbotReturn.NotYet, ClimbotReturnPolicy.Decide(ClimberFooting.Unsteady, false, true, false));
        Assert.Equal(ClimbotReturn.NotYet, ClimbotReturnPolicy.Decide(ClimberFooting.Wall, true, true, false));
        Assert.Equal(ClimbotReturn.NotYet, ClimbotReturnPolicy.Decide(ClimberFooting.Ground, true, true, false));
    }
}
