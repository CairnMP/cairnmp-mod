using System;

namespace CairnMultiplayerMod.Internal.Game.World;

/// <summary>
/// Decides whether a pawn may be teleported, from the state name Cairn reports, where it
/// lands, and when the screen fades around the move.
///
/// Only a plain grounded walk is safe. While climbing, the pawn holds live references to
/// holds and rope constraints; while falling or dead it runs its own recovery. Writing a new
/// transform under either leaves the native controller bound to geometry that is no longer
/// around it — the instability seen when bringing a player over.
///
/// Kept free of IL2CPP types so the rule itself can be tested.
/// </summary>
internal static class TeleportPolicy
{
    internal const string WalkingState = "Walking";
    internal const string DeadState = "Dead";
    internal const string InvalidState = "Invalid";

    internal static bool AllowsTeleport(string pawnState)
        => string.Equals(pawnState, WalkingState, StringComparison.Ordinal);

    internal static string DescribeRefusal(string pawnState)
    {
        if (string.IsNullOrWhiteSpace(pawnState)) return "your character is not ready";

        return pawnState switch
        {
            DeadState => "you are dead",
            InvalidState => "your character is not ready",
            _ => $"you must be walking on the ground (currently {pawnState})",
        };
    }

    /// <summary>How far beside the other climber /tp and /bring land, in metres.</summary>
    internal const float BesideMeters = 1f;

    /// <summary>The most a spot beside a climber may stand above or below their ground, in metres.</summary>
    internal const float MaxStepMeters = 0.4f;

    /// <summary>Ground whose normal leans further than about 45 degrees is a wall, not a floor.</summary>
    internal const float MinFloorNormalY = 0.7f;

    /// <summary>
    /// Spots beside a climber facing <paramref name="yawDegrees"/>, tried in order: on their
    /// right, on their left, behind them, then in front of them. Offsets in metres on x and z.
    /// </summary>
    internal static (float X, float Z)[] BesideOffsets(float yawDegrees)
    {
        var radians = yawDegrees * MathF.PI / 180f;
        var forwardX = MathF.Sin(radians) * BesideMeters;
        var forwardZ = MathF.Cos(radians) * BesideMeters;
        return new[]
        {
            (forwardZ, -forwardX),
            (-forwardZ, forwardX),
            (-forwardX, -forwardZ),
            (forwardX, forwardZ),
        };
    }

    internal static bool IsFloor(float normalY) => normalY >= MinFloorNormalY;

    internal static bool IsSameFooting(float groundY, float besideGroundY)
        => MathF.Abs(besideGroundY - groundY) <= MaxStepMeters;

    /// <summary>The screen fades to black over this long before the climber moves.</summary>
    internal const float FadeOutSeconds = 0.3f;

    /// <summary>And comes back over this long once the camera has caught up.</summary>
    internal const float FadeInSeconds = 0.4f;

    /// <summary>The screen's opacity from which it counts as black.</summary>
    internal const float BlackAlpha = 0.99f;

    /// <summary>
    /// The longest wait on Cairn's fade to black: past it, the climber moves even if the
    /// screen is not black yet, and the screen comes back even if that fade has not ended.
    /// </summary>
    internal const float MaxDarkWaitSeconds = 1f;

    /// <summary>The screen stays black at least this long: the camera may not have set off yet.</summary>
    internal const float MinHoldSeconds = 0.15f;

    /// <summary>The camera can trail far behind a long move: the screen comes back regardless.</summary>
    internal const float MaxHoldSeconds = 1f;

    /// <summary>The camera counts as still while it moves less than this in a frame, in metres.</summary>
    internal const float StillCameraMeters = 0.02f;

    /// <summary>Frames in a row the camera stays still before the screen comes back.</summary>
    internal const int StillCameraFrames = 3;

    internal static bool ShouldMoveNow(float secondsFading, float screenAlpha)
        => screenAlpha >= BlackAlpha || secondsFading >= MaxDarkWaitSeconds;

    internal static bool ShouldReveal(float secondsHolding, int stillCameraFrames)
        => secondsHolding >= MaxHoldSeconds
           || (secondsHolding >= MinHoldSeconds && stillCameraFrames >= StillCameraFrames);

    /// <summary>True once the screen may be told to come back: Cairn's fade to black has ended.</summary>
    internal static bool CanUncover(float secondsWaiting, bool fadeToBlackRunning)
        => !fadeToBlackRunning || secondsWaiting >= MaxDarkWaitSeconds;
}
