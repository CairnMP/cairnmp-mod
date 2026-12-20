using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Players;
using Il2Cpp;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.World;

/// <summary>Finds where a teleported climber stands: on the floor, beside the climber they join.</summary>
internal static class TeleportLandingInterop
{
    /// <summary>How far above the point the floor search starts, unless a roof is closer.</summary>
    private const float FloorProbeAboveMeters = 0.5f;
    private const float RoofClearanceMeters = 0.02f;
    private const float FloorProbeDepthMeters = 3.5f;
    private const float BesideCheckHeightMeters = 1f;

    /// <summary>The walking capsule's size, as Cairn reports it, for when it cannot be read.</summary>
    private const float ClimberRadiusMeters = 0.2f;
    private const float ClimberHeightMeters = 1f;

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
            if (TryFindFloor(spot, out var besideFloor) && TeleportPolicy.IsSameFooting(floor.y, besideFloor.y)
                && Fits(besideFloor, self))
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
            var above = RoomAbove(point, mask, self);
            var hits = Physics.RaycastAll(point + Vector3.up * above, Vector3.down,
                above + FloorProbeDepthMeters, mask, QueryTriggerInteraction.Ignore);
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

    /// <summary>
    /// How far the floor search may start above the point. Cairn's walking capsule is about a
    /// metre tall, so a climber stands in caves whose roof is at head height: a search started
    /// inside that roof took its top for the floor.
    /// </summary>
    private static float RoomAbove(Vector3 point, int mask, Transform self)
    {
        var room = FloorProbeAboveMeters;
        var hits = Physics.RaycastAll(point, Vector3.up, FloorProbeAboveMeters, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
            if (IsSolid(hits[i].collider, self))
                room = Math.Min(room, hits[i].distance - RoofClearanceMeters);
        return Math.Max(room, 0f);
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
    /// True when the walking capsule stands on that floor clear of rock, a step's height
    /// aside. Cairn lifts a capsule that overlaps rock: a spot against a boulder put the
    /// climber on top of it.
    /// </summary>
    private static bool Fits(Vector3 floor, Transform self)
    {
        if (!TryGetFloorMask(out var mask)) return false;
        try
        {
            ReadClimberSize(out var radius, out var height);
            var bottom = floor + Vector3.up * (TeleportPolicy.MaxStepMeters + radius);
            var top = floor + Vector3.up * Math.Max(height - radius, TeleportPolicy.MaxStepMeters + radius);
            var overlaps = Physics.OverlapCapsule(bottom, top, radius, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < overlaps.Length; i++)
                if (IsSolid(overlaps[i], self)) return false;
            return true;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.beside-fit", exception);
            return false;
        }
    }

    private static void ReadClimberSize(out float radius, out float height)
    {
        radius = ClimberRadiusMeters;
        height = ClimberHeightMeters;
        var capsule = PawnManager.Instance?.WalkingPawnController?.characterControllerCapsule;
        if (capsule == null) return;
        radius = capsule.radius;
        height = capsule.height;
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
