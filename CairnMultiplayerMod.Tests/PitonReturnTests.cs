using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class PitonReturnTests
{
    [Fact]
    public void ClimbotStandsDownOnlyWhileItsClimberIsTied()
    {
        Assert.True(PitonReturn.ClimbotStandsDown(teamPitonRules: true, tied: true));
        Assert.False(PitonReturn.ClimbotStandsDown(teamPitonRules: true, tied: false));
        Assert.False(PitonReturn.ClimbotStandsDown(teamPitonRules: false, tied: true));
    }

    [Fact]
    public void APitchRefusesTheHandover()
    {
        Assert.False(PitonReturn.AllowsHandover(pitchInForce: true));
        Assert.True(PitonReturn.AllowsHandover(pitchInForce: false));
    }

    [Fact]
    public void APitchRefusesClimbotsPocket()
    {
        Assert.False(PitonReturn.AllowsPocket(pitchInForce: true));
        Assert.True(PitonReturn.AllowsPocket(pitchInForce: false));
    }

    [Fact]
    public void APitchRefusesCairnsOwnRefill()
    {
        Assert.False(PitonReturn.AllowsNativeRefill(pitchInForce: true));
        Assert.True(PitonReturn.AllowsNativeRefill(pitchInForce: false));
    }
}
