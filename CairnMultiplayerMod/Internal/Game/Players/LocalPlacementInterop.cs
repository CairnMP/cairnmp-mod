using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Networking;
using Il2Cpp;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.Players;

/// <summary>
/// Puts the local climber at a spot with Cairn's own move. Forcing a walk while the grip is
/// on the wall leaves the body there, and the walk then falls. A standing spot uses the
/// climb exit and seats the walking capsule. A wall spot with nothing under it hovers. The
/// transform is not written: that leaves the hands on the old rock.
/// </summary>
internal static class LocalPlacementInterop
{
    /// <summary>The mode the move ended in, or null when Cairn refused it.</summary>
    internal static PawnControllerSwitcher.Mode? TryMove(
        Vector3 position, float yaw, bool climbing, bool currentlyClimbing, out string failure)
    {
        failure = null;
        try
        {
            var pawns = PawnManager.Instance;
            var switcher = pawns?.PawnControllerSwitcher;
            if (switcher == null)
            {
                failure = "the climber is not in the world";
                return null;
            }

            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var place = PracticeSwap.ChoosePlace(climbing, currentlyClimbing, SpotNeedsHover(switcher, position));
            var mode = place.Arrival switch
            {
                PracticeSwap.Arrival.Walk => PawnControllerSwitcher.Mode.Walking,
                PracticeSwap.Arrival.Climb => PawnControllerSwitcher.Mode.Climbing,
                _ => PawnControllerSwitcher.Mode.Hovering,
            };
            var context = place.LeaveClimb
                ? PawnControllerSwitcher.Context.TransitionFromClimb
                : PawnControllerSwitcher.Context.TransitionFromPawnControllerSwitcher;
            var walker = pawns.WalkingPawnController;
            // The climb exit reads this. It is what puts the capsule on the ground.
            if (place.SeatWalkingBody && walker != null)
                walker.SetSecureTeleportInfo(position, rotation * Vector3.forward);

            switcher.TransitionToMode(
                mode,
                new Il2CppSystem.Nullable<Vector3>(position),
                new Il2CppSystem.Nullable<Quaternion>(rotation),
                true,
                context,
                true);

            if (place.SeatWalkingBody && walker != null
                && switcher.CurrentMode == PawnControllerSwitcher.Mode.Walking)
            {
                walker.SetSecureTeleportInfo(position, rotation * Vector3.forward);
                walker.TryTeleportAndMoveCapsuleFromSecurePosition();
            }

            if (switcher.CurrentMode == mode) return mode;
            failure = $"the move ended in {switcher.CurrentMode}";
            return null;
        }
        catch (Exception exception)
        {
            failure = exception.Message;
            return null;
        }
    }

    /// <summary>True when that point has nothing to stand or grip on. A failed check hovers.</summary>
    private static bool SpotNeedsHover(PawnControllerSwitcher switcher, Vector3 position)
    {
        try
        {
            return switcher.ShouldHoverAtPos(position);
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("placement.hover-check", exception);
            return true;
        }
    }
}
