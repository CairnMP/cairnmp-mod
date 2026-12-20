using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Players;
using Il2Cpp;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.World;

/// <summary>Finds where a teleported climber stands: on the floor, beside the climber they join.</summary>
internal static class TeleportLandingInterop
{
    private const float FloorProbeAboveMeters = 1f;
    private const float FloorProbeDepthMeters = 3f;
    private const float BesideCheckHeightMeters = 1f;

    /// <summary>
    /// Cairn's layers a climber stands on. The physics matrix cannot say: read through
    /// IL2CPP, it reports every pair of layers as ignored.
    /// </summary>
    private static readonly string[] FloorLayerNames = { "Default", "Ground", "ClimbingWall", "LedgeWalking" };

    private static int _floorMask;

    /// <summary>
    /// Where a climber teleported to another lands: on the floor a step beside them, or on
    /// the floor where they stand when nothing beside them fits.
    /// </summary>
    internal static Vector3 LandingBeside(Vector3 climber, float yawDeg)
    {
        if (!TryFindFloor(climber, out var floor)) return climber;

        var self = LocalClimber();
        var chest = Vector3.up * BesideCheckHeightMeters;
        foreach (var (x, z) in TeleportPolicy.BesideOffsets(yawDeg))
        {
            var spot = new Vector3(floor.x + x, floor.y, floor.z + z);
            if (IsBlocked(floor + chest, spot + chest, self)) continue;
            if (TryFindFloor(spot, out var besideFloor) && TeleportPolicy.IsSameFooting(floor.y, besideFloor.y))
                return besideFloor;
        }

        return floor;
    }

    /// <summary>
    /// The floor under a point, within reach. A climber's pose is sent at hip height, and
    /// Cairn props a walk placed in the air on an invisible floor that stays there: aimed at
    /// another climber's pose, the climber stood on it, level with the other's hip. Those
    /// invisible floors are skipped.
    /// </summary>
    internal static bool TryFindFloor(Vector3 point, out Vector3 floor)
    {
        floor = point;
        if (!TryGetFloorMask(out var mask)) return false;
        try
        {
            var self = LocalClimber();
            var hits = Physics.RaycastAll(point + Vector3.up * FloorProbeAboveMeters, Vector3.down,
                FloorProbeAboveMeters + FloorProbeDepthMeters, mask, QueryTriggerInteraction.Ignore);
            var nearest = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                if (hit.distance >= nearest || !TeleportPolicy.IsFloor(hit.normal.y) || !IsSolid(hit.collider, self))
                    continue;
                nearest = hit.distance;
                floor = hit.point;
            }

            return nearest < float.MaxValue;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.find-floor", exception);
            return false;
        }
    }

    private static bool IsBlocked(Vector3 from, Vector3 to, Transform self)
    {
        if (!TryGetFloorMask(out var mask)) return true;
        try
        {
            var line = to - from;
            var hits = Physics.RaycastAll(from, line.normalized, line.magnitude, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
                if (IsSolid(hits[i].collider, self)) return true;
            return false;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.beside-line", exception);
            return true;
        }
    }

    /// <summary>
    /// The teleported climber's own body is in the way of the checks around them: a /bring
    /// looks around the host, whose climber carries a solid collider at chest height.
    /// </summary>
    private static bool IsSolid(Collider collider, Transform self)
        => (self == null || !collider.transform.IsChildOf(self))
           && collider.GetComponentInParent<WalkingInvisibleGround>() == null;

    private static Transform LocalClimber()
    {
        var climber = LocalPlayerInterop.TryGetMCGameObject();
        return climber != null ? climber.transform : null;
    }

    private static bool TryGetFloorMask(out int mask)
    {
        if (_floorMask == 0)
        {
            try { _floorMask = LayerMask.GetMask(FloorLayerNames); }
            catch (Exception exception) { ModLog.SuppressedException("teleport.floor-mask", exception); }
        }

        mask = _floorMask;
        return mask != 0;
    }
}
