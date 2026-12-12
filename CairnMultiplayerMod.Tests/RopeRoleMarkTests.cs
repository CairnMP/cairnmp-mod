using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class RopeRoleMarkTests
{
    [Fact]
    public void NobodyIsMarkedWithoutTwoEndsOnTheRope()
    {
        Assert.False(RopeRoleMarkPolicy.Visible(0, 0, namesShown: true));
        Assert.False(RopeRoleMarkPolicy.Visible(4, 4, namesShown: true));
        Assert.Equal(RopeRoleMarkKind.None, RopeRoleMarkPolicy.For(4, 4, 0));
    }

    [Fact]
    public void TheHeadWearsTheCairnTheTailTheStoneAndTheMiddleNothing()
    {
        Assert.Equal(RopeRoleMarkKind.Cairn, RopeRoleMarkPolicy.For(4, headId: 4, tailId: 7));
        Assert.Equal(RopeRoleMarkKind.Stone, RopeRoleMarkPolicy.For(7, headId: 4, tailId: 7));
        Assert.Equal(RopeRoleMarkKind.None, RopeRoleMarkPolicy.For(9, headId: 4, tailId: 7));
    }

    [Fact]
    public void HidingNamesHidesTheMarks()
    {
        Assert.True(RopeRoleMarkPolicy.Visible(4, 7, namesShown: true));
        Assert.False(RopeRoleMarkPolicy.Visible(4, 7, namesShown: false));
    }
}
