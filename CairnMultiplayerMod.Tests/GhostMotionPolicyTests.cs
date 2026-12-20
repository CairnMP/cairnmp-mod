using CairnMultiplayerMod.Internal.Game.Players;
using Xunit;

namespace CairnMultiplayerMod.Tests;

/// <summary>
/// A ghost glides to each new pose. Across a teleport that glide crossed the whole distance,
/// so only a jump no climber makes between two poses goes straight there.
/// </summary>
public sealed class GhostMotionPolicyTests
{
    [Fact]
    public void ATeleportJumpsStraightThere()
    {
        Assert.True(GhostMotionPolicy.IsTeleport(6f));
        Assert.True(GhostMotionPolicy.IsTeleport(300f));
    }

    [Theory]
    [InlineData(0f)]
    // Walking at 5 m/s, poses 30 times a second.
    [InlineData(0.17f)]
    // Falling at 60 m/s.
    [InlineData(2f)]
    public void EverythingAClimberDoesKeepsTheGlide(float metresBetweenPoses)
        => Assert.False(GhostMotionPolicy.IsTeleport(metresBetweenPoses));
}
