using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

[Collection("RopeTeamSession")]
public sealed class RopeDisconnectTests
{
    [Fact]
    public void ANeighbourLeavingWhileThisClimberHangsArmsTheDropBeforeTheLinkIsRemoved()
    {
        Reset();
        RopeLinkState.Apply(4, 7, true);

        var stillTied = false;
        var armedWhileTied = false;
        Assert.True(RopeDisconnect.Untie(4, 7, localHanging: true, () =>
        {
            stillTied = RopeLinkState.IsLinked(4, 7);
            armedWhileTied = PartnerFallSession.DropPending;
        }));

        Assert.True(stillTied);
        Assert.True(armedWhileTied);
        Assert.False(RopeLinkState.IsLinked(4, 7));
        Assert.True(PartnerFallSession.DropPending);
    }

    [Fact]
    public void SomeoneElseLeavingLeavesTheTieAlone()
    {
        Reset();
        RopeLinkState.Apply(4, 7, true);
        RopeLinkState.Apply(7, 9, true);

        Assert.False(RopeDisconnect.Untie(4, 9, localHanging: true, whileTied: null));

        Assert.True(RopeLinkState.IsLinked(4, 7));
        Assert.True(RopeLinkState.IsLinked(7, 9));
        Assert.False(PartnerFallSession.DropPending);
    }

    [Fact]
    public void AMiddleClimberLeavingTheSessionUntiesBothNeighboursBeforeTheRopeIsReleased()
    {
        Reset();
        RopeLinkState.Apply(4, 7, true);
        RopeLinkState.Apply(7, 9, true);
        var neighbours = new List<int>();
        RopeLinkState.CopyNeighbours(7, neighbours);
        var steps = new List<string>();

        RopeDisconnect.EndSession(
            7,
            neighbours,
            localHanging: true,
            neighbour => steps.Add((PartnerFallSession.DropPending ? "untie " : "untie-without-drop ") + neighbour),
            () => steps.Add("release"));

        Assert.Equal(new[] { "untie 9", "untie 4", "release" }, steps);
        Assert.False(RopeLinkState.IsTied(7));
        Assert.True(PartnerFallSession.DropPending);
    }

    private static void Reset()
    {
        RopeLinkState.Clear();
        PartnerFallSession.Reset();
    }
}
