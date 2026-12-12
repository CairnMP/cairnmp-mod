using System.Collections.Generic;
using CairnMultiplayer.Shared;
using Xunit;

namespace CairnMultiplayerShared.Tests;

public class RopeChainRulesTests
{
    private static readonly List<(int Owner, int Next)> NoLinks = new();

    [Fact]
    public void TwoFreeClimbersMakeTheRequesterTheOwner()
    {
        Assert.Equal(RopeLinkRefusal.None, RopeChainRules.TryLink(1, 2, NoLinks, out var owner, out var next));
        Assert.Equal(1, owner);
        Assert.Equal(2, next);
    }

    [Fact]
    public void AFreeClimberJoinsAtTheFreeEndOfARope()
    {
        var links = new List<(int Owner, int Next)> { (1, 2) };

        // 3 asks 2, who already has a Previous: 2 owns the new segment.
        Assert.Equal(RopeLinkRefusal.None, RopeChainRules.TryLink(3, 2, links, out var owner, out var next));
        Assert.Equal((2, 3), (owner, next));

        // 3 asks 1, who already has a Next: 3 owns the new segment and 1 is tied behind it.
        Assert.Equal(RopeLinkRefusal.None, RopeChainRules.TryLink(3, 1, links, out owner, out next));
        Assert.Equal((3, 1), (owner, next));
    }

    [Fact]
    public void TheMiddleOfARopeHasNoFreeEnd()
    {
        var links = new List<(int Owner, int Next)> { (1, 2), (2, 3) };
        Assert.Equal(RopeLinkRefusal.NoFreeEnd, RopeChainRules.TryLink(4, 2, links, out _, out _));
    }

    [Fact]
    public void ARopeCannotCloseIntoALoop()
    {
        var links = new List<(int Owner, int Next)> { (1, 2), (2, 3) };
        Assert.Equal(RopeLinkRefusal.SameRope, RopeChainRules.TryLink(3, 1, links, out _, out _));
        Assert.Equal(RopeLinkRefusal.SameRope, RopeChainRules.TryLink(1, 2, links, out _, out _));
    }

    [Fact]
    public void InvalidClimbersAreRefused()
    {
        Assert.Equal(RopeLinkRefusal.InvalidClimber, RopeChainRules.TryLink(1, 1, NoLinks, out _, out _));
        Assert.Equal(RopeLinkRefusal.InvalidClimber, RopeChainRules.TryLink(0, 2, NoLinks, out _, out _));
        Assert.Equal(RopeLinkRefusal.InvalidClimber, RopeChainRules.TryLink(2, -5, NoLinks, out _, out _));
    }

    [Fact]
    public void ARopeHoldsAtMostEightClimbers()
    {
        var links = new List<(int Owner, int Next)>();
        for (var id = 1; id < RopeChainRules.MaxClimbers; id++) links.Add((id, id + 1));
        Assert.Equal(RopeChainRules.MaxClimbers, RopeChainRules.ClimbersOnRope(1, links));
        Assert.Equal(RopeLinkRefusal.RopeFull, RopeChainRules.TryLink(99, RopeChainRules.MaxClimbers, links, out _, out _));

        var shorter = links.GetRange(0, RopeChainRules.MaxClimbers - 2);
        Assert.Equal(RopeLinkRefusal.None, RopeChainRules.TryLink(99, RopeChainRules.MaxClimbers - 1, shorter, out _, out _));
    }

    [Fact]
    public void TheClimbersOfARopeAreListedFromTheFirstOwnerWhereverTheSearchStarts()
    {
        var links = new List<(int Owner, int Next)> { (3, 1), (5, 9), (1, 7) };
        var climbers = new List<int> { 42 };

        RopeChainRules.CopyClimbersOnRope(7, links, climbers);
        Assert.Equal(new[] { 3, 1, 7 }, climbers);

        RopeChainRules.CopyClimbersOnRope(8, links, climbers);
        Assert.Equal(new[] { 8 }, climbers);

        RopeChainRules.CopyClimbersOnRope(0, links, climbers);
        Assert.Empty(climbers);
    }

    [Fact]
    public void TwoRopesJoinOnlyWhileTheTotalFits()
    {
        var links = new List<(int Owner, int Next)> { (1, 2), (2, 3), (3, 4), (5, 6), (6, 7), (7, 8), (8, 9) };
        Assert.Equal(RopeLinkRefusal.RopeFull, RopeChainRules.TryLink(4, 5, links, out _, out _));
        links.RemoveAt(links.Count - 1);
        Assert.Equal(RopeLinkRefusal.None, RopeChainRules.TryLink(4, 5, links, out var owner, out var next));
        Assert.Equal((4, 5), (owner, next));
    }

    [Fact]
    public void PitonsGoOnTheOwnLifelineOrTheOneAheadOnTheRope()
    {
        var links = new List<(int Owner, int Next)> { (1, 2), (2, 3) };
        Assert.Equal(1, RopeChainRules.RopeOwnerFor(1, links));
        Assert.Equal(2, RopeChainRules.RopeOwnerFor(2, links));
        Assert.Equal(2, RopeChainRules.RopeOwnerFor(3, links));
        Assert.Equal(9, RopeChainRules.RopeOwnerFor(9, links));

        Assert.True(RopeChainRules.MayPlaceOnRopeOf(3, 2, links));
        Assert.True(RopeChainRules.MayPlaceOnRopeOf(3, 3, links));
        // The middle climber passes pitons between both segments.
        Assert.True(RopeChainRules.MayPlaceOnRopeOf(2, 1, links));
        Assert.True(RopeChainRules.MayPlaceOnRopeOf(2, 2, links));
        Assert.False(RopeChainRules.MayPlaceOnRopeOf(3, 1, links));
        Assert.False(RopeChainRules.MayPlaceOnRopeOf(1, 2, links));
        Assert.False(RopeChainRules.MayPlaceOnRopeOf(9, 1, links));
        Assert.False(RopeChainRules.MayPlaceOnRopeOf(0, 0, links));
    }

    [Fact]
    public void ATiedRopesPitonsAreTakenOnlyFromThatRope()
    {
        var links = new List<(int Owner, int Next)> { (1, 2), (4, 5) };
        Assert.True(RopeChainRules.MayTakeFromRopeOf(2, 1, links));
        Assert.True(RopeChainRules.MayTakeFromRopeOf(1, 1, links));
        Assert.False(RopeChainRules.MayTakeFromRopeOf(4, 1, links));
        Assert.False(RopeChainRules.MayTakeFromRopeOf(9, 1, links));
        // Untied climbers share what untied climbers left.
        Assert.True(RopeChainRules.MayTakeFromRopeOf(9, 8, links));
        Assert.False(RopeChainRules.MayTakeFromRopeOf(1, 8, links));
        Assert.True(RopeChainRules.MayTakeFromRopeOf(8, 8, links));
    }

    [Fact]
    public void TheHigherEndLeadsAndTheMiddleIsAlwaysMiddle()
    {
        Assert.Equal(RopeRole.Free, RopeChainRules.RoleOf(false, false, 10f, 0f, RopeRole.Tail));
        Assert.Equal(RopeRole.Middle, RopeChainRules.RoleOf(true, true, 10f, 0f, RopeRole.Head));
        Assert.Equal(RopeRole.Head, RopeChainRules.RoleOf(true, false, 10f, 0f, RopeRole.Tail));
        Assert.Equal(RopeRole.Tail, RopeChainRules.RoleOf(true, false, 0f, 10f, RopeRole.Head));
    }

    [Fact]
    public void ClimbersSideBySideKeepTheirRoles()
    {
        var close = RopeChainRules.RoleSwapMeters * 0.5f;
        Assert.Equal(RopeRole.Tail, RopeChainRules.RoleOf(true, false, close, 0f, RopeRole.Tail));
        Assert.Equal(RopeRole.Head, RopeChainRules.RoleOf(true, false, -close, 0f, RopeRole.Head));
        // A fresh tie at the same height lets both ends place.
        Assert.Equal(RopeRole.Head, RopeChainRules.RoleOf(true, false, 0f, 0f, RopeRole.Free));
        Assert.Equal(RopeRole.Head, RopeChainRules.RoleOf(true, false, float.NaN, 0f, RopeRole.Free));
    }

    [Fact]
    public void OnlyTheHeadPlacesAndOnlyTheTailTakes()
    {
        Assert.True(RopeChainRules.MayPlace(RopeRole.Free));
        Assert.True(RopeChainRules.MayPlace(RopeRole.Head));
        Assert.False(RopeChainRules.MayPlace(RopeRole.Middle));
        Assert.False(RopeChainRules.MayPlace(RopeRole.Tail));
        Assert.True(RopeChainRules.MayTake(RopeRole.Free));
        Assert.True(RopeChainRules.MayTake(RopeRole.Tail));
        Assert.False(RopeChainRules.MayTake(RopeRole.Middle));
        Assert.False(RopeChainRules.MayTake(RopeRole.Head));
    }

    [Fact]
    public void AnEndClimberHasOneNeighbour()
    {
        var links = new List<(int Owner, int Next)> { (1, 2), (2, 3) };
        Assert.Equal(2, RopeChainRules.EndNeighbourOf(1, links));
        Assert.Equal(2, RopeChainRules.EndNeighbourOf(3, links));
        Assert.Equal(0, RopeChainRules.EndNeighbourOf(2, links));
        Assert.Equal(0, RopeChainRules.EndNeighbourOf(7, links));
    }
}
