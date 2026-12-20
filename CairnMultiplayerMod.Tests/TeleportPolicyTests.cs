using System;
using CairnMultiplayerMod.Internal.Game.World;
using Xunit;

namespace CairnMultiplayerMod.Tests;

/// <summary>
/// Teleporting a pawn that is not walking is what makes "bring a player to me" unstable:
/// climbing holds live references to holds and rope constraints, falling and dying run their
/// own recovery. The rule guards the pawn being MOVED, whichever command started the move.
/// </summary>
public sealed class TeleportPolicyTests
{
    [Fact]
    public void OnlyAGroundedWalkAllowsATeleport()
        => Assert.True(TeleportPolicy.AllowsTeleport("Walking"));

    [Theory]
    [InlineData("Climbing")]
    [InlineData("Falling")]
    [InlineData("Dead")]
    [InlineData("Invalid")]
    [InlineData("Crawling")]
    [InlineData("")]
    [InlineData(null)]
    public void EveryOtherPawnStateIsRefused(string state)
        => Assert.False(TeleportPolicy.AllowsTeleport(state));

    [Fact]
    public void WalkingIsMatchedExactly()
    {
        Assert.False(TeleportPolicy.AllowsTeleport("walking"));
        Assert.False(TeleportPolicy.AllowsTeleport("Walking "));
        Assert.False(TeleportPolicy.AllowsTeleport("WalkingOnWall"));
    }

    [Fact]
    public void RefusalNamesTheStateSoThePlayerKnowsWhatToChange()
    {
        Assert.Contains("Climbing", TeleportPolicy.DescribeRefusal("Climbing"));
        Assert.Contains("walking", TeleportPolicy.DescribeRefusal("Climbing"));
    }

    [Theory]
    [InlineData("Dead", "dead")]
    [InlineData("Invalid", "not ready")]
    [InlineData("", "not ready")]
    [InlineData(null, "not ready")]
    public void KnownStatesGetTheirOwnWording(string state, string expected)
        => Assert.Contains(expected, TeleportPolicy.DescribeRefusal(state));

    [Fact]
    public void RefusalIsAlwaysSomethingWeCanShow()
    {
        foreach (var state in new[] { "Walking", "Climbing", "Dead", "Invalid", "", null, "Anything" })
            Assert.False(string.IsNullOrWhiteSpace(TeleportPolicy.DescribeRefusal(state)));
    }

    [Fact]
    public void TheClimberLandsOnTheOtherClimbersRightFirst()
    {
        // Facing +z, the right is +x; facing +x, the right is -z.
        AssertOffsets(TeleportPolicy.BesideOffsets(0f), (1f, 0f), (-1f, 0f), (0f, -1f), (0f, 1f));
        AssertOffsets(TeleportPolicy.BesideOffsets(90f), (0f, -1f), (0f, 1f), (-1f, 0f), (1f, 0f));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(37f)]
    [InlineData(-200f)]
    public void EverySpotBesideIsAStepAway(float yaw)
    {
        foreach (var (x, z) in TeleportPolicy.BesideOffsets(yaw))
            Assert.Equal(TeleportPolicy.BesideMeters, MathF.Sqrt(x * x + z * z), 3);
    }

    [Fact]
    public void ASpotBesideMustBeOnTheSameFooting()
    {
        Assert.True(TeleportPolicy.IsSameFooting(-690f, -689.7f));
        Assert.True(TeleportPolicy.IsSameFooting(-690f, -690.35f));
        Assert.False(TeleportPolicy.IsSameFooting(-690f, -692f));
        Assert.False(TeleportPolicy.IsSameFooting(-690f, -689.2f));
    }

    [Fact]
    public void AWallIsNoFloor()
    {
        Assert.True(TeleportPolicy.IsFloor(1f));
        Assert.True(TeleportPolicy.IsFloor(0.8f));
        Assert.False(TeleportPolicy.IsFloor(0.3f));
    }

    [Fact]
    public void TheClimberMovesOnceTheScreenIsDark()
    {
        Assert.False(TeleportPolicy.ShouldMoveNow(0.1f, 0.4f));
        Assert.True(TeleportPolicy.ShouldMoveNow(0.3f, 1f));
    }

    [Fact]
    public void AFadeThatNeverGetsDarkStillMovesTheClimber()
        => Assert.True(TeleportPolicy.ShouldMoveNow(TeleportPolicy.MaxDarkWaitSeconds, 0.2f));

    [Fact]
    public void TheScreenComesBackOnceTheCameraIsStill()
    {
        Assert.False(TeleportPolicy.ShouldReveal(0.05f, TeleportPolicy.StillCameraFrames));
        Assert.False(TeleportPolicy.ShouldReveal(0.3f, TeleportPolicy.StillCameraFrames - 1));
        Assert.True(TeleportPolicy.ShouldReveal(0.3f, TeleportPolicy.StillCameraFrames));
    }

    [Fact]
    public void TheScreenComesBackEvenWhileTheCameraStillMoves()
        => Assert.True(TeleportPolicy.ShouldReveal(TeleportPolicy.MaxHoldSeconds, 0));

    [Fact]
    public void TheScreenComesBackOnlyOnceCairnsFadeToBlackHasEnded()
    {
        Assert.False(TeleportPolicy.CanUncover(0f, fadeToBlackRunning: true));
        Assert.True(TeleportPolicy.CanUncover(0f, fadeToBlackRunning: false));
    }

    [Fact]
    public void AFadeToBlackThatNeverEndsStillLetsTheScreenComeBack()
        => Assert.True(TeleportPolicy.CanUncover(TeleportPolicy.MaxDarkWaitSeconds, fadeToBlackRunning: true));

    private static void AssertOffsets((float X, float Z)[] actual, params (float X, float Z)[] expected)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].X, actual[i].X, 3);
            Assert.Equal(expected[i].Z, actual[i].Z, 3);
        }
    }
}
