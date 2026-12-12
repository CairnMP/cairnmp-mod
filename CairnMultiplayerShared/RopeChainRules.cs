using System.Collections.Generic;

namespace CairnMultiplayer.Shared;

/// <summary>Why a tie was refused.</summary>
public enum RopeLinkRefusal : byte
{
    None = 0,
    InvalidClimber = 1,
    /// <summary>The two climbers are already on the same rope.</summary>
    SameRope = 2,
    /// <summary>Neither climber has a free end facing the other.</summary>
    NoFreeEnd = 3,
    /// <summary>The joined rope would carry more than <see cref="RopeChainRules.MaxClimbers"/>.</summary>
    RopeFull = 4,
}

/// <summary>Where a climber sits on their rope.</summary>
public enum RopeRole : byte
{
    /// <summary>Not tied. Places and takes up pitons alone.</summary>
    Free = 0,
    /// <summary>The higher end of the rope. Places the pitons.</summary>
    Head = 1,
    /// <summary>Between two climbers. Passes pitons from one segment to the other.</summary>
    Middle = 2,
    /// <summary>The lower end of the rope. Takes the pitons up.</summary>
    Tail = 3,
}

/// <summary>
/// Climbers tied in one line, as Cairn's own shared rope does it. Each link is a rope
/// segment from its owner to the next climber: the owner carries that segment's rope and
/// pitons on their lifeline, and the next climber is tied where Climbot would be.
/// The host and every client apply the same rules.
/// </summary>
public static class RopeChainRules
{
    /// <summary>Cairn's own shared rope holds at most eight climbers.</summary>
    public const int MaxClimbers = 8;

    /// <summary>The host accepts a take-up only from a climber this close to the piton.</summary>
    public const float RecoverReachMeters = 5f;

    /// <summary>The two ends of a rope swap head and tail once one is this much higher.</summary>
    public const float RoleSwapMeters = 0.5f;

    public static int NextOf(int climber, IReadOnlyList<(int Owner, int Next)> links)
    {
        for (var i = 0; i < links.Count; i++)
            if (links[i].Owner == climber) return links[i].Next;
        return 0;
    }

    public static int PreviousOf(int climber, IReadOnlyList<(int Owner, int Next)> links)
    {
        for (var i = 0; i < links.Count; i++)
            if (links[i].Next == climber) return links[i].Owner;
        return 0;
    }

    public static bool IsTied(int climber, IReadOnlyList<(int Owner, int Next)> links)
        => NextOf(climber, links) > 0 || PreviousOf(climber, links) > 0;

    public static bool IsMiddle(int climber, IReadOnlyList<(int Owner, int Next)> links)
        => NextOf(climber, links) > 0 && PreviousOf(climber, links) > 0;

    /// <summary>
    /// Whose lifeline holds the pitons this climber places: their own while they lead a
    /// segment or climb untied, otherwise the climber they are tied behind.
    /// </summary>
    public static int RopeOwnerFor(int climber, IReadOnlyList<(int Owner, int Next)> links)
    {
        if (NextOf(climber, links) > 0) return climber;
        var previous = PreviousOf(climber, links);
        return previous > 0 ? previous : climber;
    }

    /// <summary>
    /// A climber may put a piton on their own lifeline, or on the lifeline of the climber
    /// they are tied behind. The middle climber reaches both, which is how a piton is passed.
    /// </summary>
    public static bool MayPlaceOnRopeOf(int placer, int ropeOwner, IReadOnlyList<(int Owner, int Next)> links)
        => placer > 0 && ropeOwner > 0 && (ropeOwner == placer || ropeOwner == PreviousOf(placer, links));

    /// <summary>
    /// The pitons of a tied climber protect their rope: only a climber on that rope takes
    /// them up. Pitons left by an untied climber are free to any untied climber.
    /// </summary>
    public static bool MayTakeFromRopeOf(int taker, int ropeOwner, IReadOnlyList<(int Owner, int Next)> links)
        => taker > 0 && ropeOwner > 0
           && (taker == ropeOwner || SameRope(taker, ropeOwner, links)
               || (!IsTied(taker, links) && !IsTied(ropeOwner, links)));

    public static bool SameRope(int a, int b, IReadOnlyList<(int Owner, int Next)> links)
    {
        if (a <= 0 || b <= 0) return false;
        if (a == b) return true;
        var head = FirstOf(a, links);
        var climber = head;
        for (var steps = 0; climber > 0 && steps <= links.Count; steps++)
        {
            if (climber == b) return true;
            climber = NextOf(climber, links);
        }

        return false;
    }

    public static int ClimbersOnRope(int climber, IReadOnlyList<(int Owner, int Next)> links)
    {
        if (climber <= 0) return 0;
        var count = 0;
        var current = FirstOf(climber, links);
        for (var steps = 0; current > 0 && steps <= links.Count; steps++)
        {
            count++;
            current = NextOf(current, links);
        }

        return count;
    }

    /// <summary>Everyone on this climber's rope, from the first owner to the last climber.</summary>
    public static void CopyClimbersOnRope(int climber, IReadOnlyList<(int Owner, int Next)> links, List<int> into)
    {
        into.Clear();
        if (climber <= 0) return;
        var current = FirstOf(climber, links);
        for (var steps = 0; current > 0 && steps <= links.Count; steps++)
        {
            into.Add(current);
            current = NextOf(current, links);
        }
    }

    /// <summary>
    /// Ties <paramref name="requester"/> to <paramref name="target"/>. Two free climbers make
    /// the requester the owner. A climber joins a rope only at an end, and the owner is
    /// whoever faces the other with a free <c>Next</c>.
    /// </summary>
    public static RopeLinkRefusal TryLink(int requester, int target,
        IReadOnlyList<(int Owner, int Next)> links, out int owner, out int next)
    {
        owner = 0;
        next = 0;
        if (requester <= 0 || target <= 0 || requester == target) return RopeLinkRefusal.InvalidClimber;
        if (SameRope(requester, target, links)) return RopeLinkRefusal.SameRope;
        if (ClimbersOnRope(requester, links) + ClimbersOnRope(target, links) > MaxClimbers)
            return RopeLinkRefusal.RopeFull;

        if (NextOf(requester, links) <= 0 && PreviousOf(target, links) <= 0)
        {
            owner = requester;
            next = target;
            return RopeLinkRefusal.None;
        }

        if (NextOf(target, links) <= 0 && PreviousOf(requester, links) <= 0)
        {
            owner = target;
            next = requester;
            return RopeLinkRefusal.None;
        }

        return RopeLinkRefusal.NoFreeEnd;
    }

    /// <summary>The one neighbour of a climber at an end of the rope, or 0 for a free or middle climber.</summary>
    public static int EndNeighbourOf(int climber, IReadOnlyList<(int Owner, int Next)> links)
    {
        var next = NextOf(climber, links);
        var previous = PreviousOf(climber, links);
        if (next > 0 && previous > 0) return 0;
        return next > 0 ? next : previous;
    }

    /// <summary>
    /// The head is the higher end, as in Cairn: the climber above places and the one below
    /// takes up. Within <see cref="RoleSwapMeters"/> of each other the ends keep the roles
    /// they had, so two climbers side by side do not swap on every step.
    /// </summary>
    public static RopeRole RoleOf(bool tied, bool middle, float height, float neighbourHeight, RopeRole previous)
    {
        if (!tied) return RopeRole.Free;
        if (middle) return RopeRole.Middle;
        var above = height - neighbourHeight;
        if (!float.IsFinite(above)) return previous is RopeRole.Head or RopeRole.Tail ? previous : RopeRole.Head;
        if (above >= RoleSwapMeters) return RopeRole.Head;
        if (above <= -RoleSwapMeters) return RopeRole.Tail;
        return previous is RopeRole.Head or RopeRole.Tail ? previous : RopeRole.Head;
    }

    public static bool MayPlace(RopeRole role) => role is RopeRole.Free or RopeRole.Head;

    public static bool MayTake(RopeRole role) => role is RopeRole.Free or RopeRole.Tail;

    private static int FirstOf(int climber, IReadOnlyList<(int Owner, int Next)> links)
    {
        var first = climber;
        for (var steps = 0; steps <= links.Count; steps++)
        {
            var previous = PreviousOf(first, links);
            if (previous <= 0) return first;
            first = previous;
        }

        return first;
    }
}
