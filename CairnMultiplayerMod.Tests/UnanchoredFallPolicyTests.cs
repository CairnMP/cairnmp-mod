using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class UnanchoredFallPolicyTests
{
    [Fact]
    public void APitonBetweenTheClimbersHoldsTheFall()
    {
        foreach (var local in new[] { ClimberFooting.Wall, ClimberFooting.Ground, ClimberFooting.Unsteady })
        {
            Assert.Equal(UnanchoredFall.None, UnanchoredFallPolicy.React(true, local, true));
            Assert.Equal(UnanchoredFall.None, UnanchoredFallPolicy.React(true, local, false));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutAPitonTheFallTakesAClimberOffTheWall(bool cameOffWall)
        => Assert.Equal(UnanchoredFall.OffTheWall, UnanchoredFallPolicy.React(false, ClimberFooting.Wall, cameOffWall));

    [Fact]
    public void ANeighbourComingOffTheWallPullsAClimberOnTheGroundOffTheirFeet()
        => Assert.Equal(UnanchoredFall.OffTheirFeet, UnanchoredFallPolicy.React(false, ClimberFooting.Ground, true));

    [Fact]
    public void AHopDownALedgePullsNobodyOnTheGround()
        => Assert.Equal(UnanchoredFall.None, UnanchoredFallPolicy.React(false, ClimberFooting.Ground, false));
}
