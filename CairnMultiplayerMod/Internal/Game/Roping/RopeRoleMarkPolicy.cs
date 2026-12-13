namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>Which mark, if any, sits above a climber.</summary>
internal enum RopeRoleMarkKind
{
    None = 0,

    /// <summary>Three stacked stones. The head of the rope wears this: the highest climber, who places.</summary>
    Cairn,

    /// <summary>One flat stone. The tail wears this: the lowest climber, who takes pitons back.</summary>
    Stone,
}

/// <summary>
/// Who wears a mark on this climber's rope. A climber in the middle wears none. Without a
/// tie there is no head or tail, and hiding player names hides the marks with them.
/// </summary>
internal static class RopeRoleMarkPolicy
{
    internal static bool Visible(int headId, int tailId, bool namesShown)
        => namesShown && headId > 0 && tailId > 0 && headId != tailId;

    internal static RopeRoleMarkKind For(int playerId, int headId, int tailId)
    {
        if (!Visible(headId, tailId, namesShown: true)) return RopeRoleMarkKind.None;
        if (playerId == headId) return RopeRoleMarkKind.Cairn;
        if (playerId == tailId) return RopeRoleMarkKind.Stone;
        return RopeRoleMarkKind.None;
    }
}
