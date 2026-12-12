using System.Collections.Generic;
using CairnMultiplayer.Shared;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// The rope segments the host has announced. Each one runs from its owner, who carries the
/// rope and its pitons, to the next climber. The network writes it from ServerRopeClip; the
/// rope, the pitons and the prompts read it.
/// </summary>
internal static class RopeLinkState
{
    private static readonly List<(int Owner, int Next)> _links = new();

    public static IReadOnlyList<(int Owner, int Next)> Links => _links;

    /// <summary>Goes up on every change, so readers can cache what they derive from the links.</summary>
    public static int Version { get; private set; }

    public static int Count => _links.Count;

    public static void Apply(int owner, int next, bool clip)
    {
        if (owner == next) return;
        if (!clip)
        {
            var index = IndexOf(owner, next);
            if (index < 0) return;
            _links.RemoveAt(index);
            Version++;
            return;
        }

        if (RopeChainRules.TryLink(owner, next, _links, out var resolvedOwner, out var resolvedNext)
                != RopeLinkRefusal.None
            || resolvedOwner != owner || resolvedNext != next) return;
        _links.Add((owner, next));
        Version++;
    }

    public static bool IsLinked(int a, int b) => a != b && IndexOf(a, b) >= 0;

    public static bool IsTied(int playerId) => RopeChainRules.IsTied(playerId, _links);

    public static int NextOf(int playerId) => RopeChainRules.NextOf(playerId, _links);

    public static int PreviousOf(int playerId) => RopeChainRules.PreviousOf(playerId, _links);

    public static void CopyNeighbours(int playerId, List<int> into)
    {
        into.Clear();
        var next = NextOf(playerId);
        if (next > 0) into.Add(next);
        var previous = PreviousOf(playerId);
        if (previous > 0) into.Add(previous);
    }

    public static void RemovePlayer(int playerId)
    {
        if (_links.RemoveAll(link => link.Owner == playerId || link.Next == playerId) > 0) Version++;
    }

    public static void Clear()
    {
        if (_links.Count == 0) return;
        _links.Clear();
        Version++;
    }

    private static int IndexOf(int a, int b)
    {
        for (var i = 0; i < _links.Count; i++)
        {
            var (owner, next) = _links[i];
            if ((owner == a && next == b) || (owner == b && next == a)) return i;
        }

        return -1;
    }
}
