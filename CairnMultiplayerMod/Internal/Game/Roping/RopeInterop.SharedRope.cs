using System;
using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Players;
using Il2Cpp;
using Il2CppTheGameBakers.Cairn;
using Il2CppTheGameBakers.Cairn.Netplay;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// The tie, built the way Cairn's own shared-rope mode builds it. A segment is the securing
/// rope of the climber who owns it: its End on that climber's harness, its Begin on the next
/// climber's harness, where Climbot would stand. Every machine builds every segment, on the
/// local climber or on a ghost. A local owner uses the rope Cairn keeps on the climber for
/// multiplayer; a remote owner's segment is the rope on their ghost harness. Pitons on the
/// owner's lifeline are clipped to that rope, so a fall on either end is caught by them.
/// Climbot steps aside while this climber is tied, as in Cairn's mode: it would put its own
/// rope back on the lifeline every frame. Untied, it takes the pitons left up there back.
/// </summary>
internal static partial class RopeInterop
{
    private sealed class Segment
    {
        internal int Owner;
        internal int Next;
        internal bool LocalOwner;
        internal LogicalRope Rope;
        internal Lifeline OwnerLifeline;
        internal Harness OwnerHarness;
        internal Harness NextHarness;
        internal int ActivatedFrame;
        internal bool Attached;
    }

    /// <summary>How often the ghosts under the segments are checked for a rebuild.</summary>
    private const float SegmentCheckSeconds = 0.5f;

    private static readonly Dictionary<(int Owner, int Next), Segment> _segments = new();
    private static readonly List<(int Owner, int Next)> _segmentKeys = new();
    private static readonly HashSet<(int Owner, int Next)> _segmentMissLogged = new();
    private static int _segmentsVersion = -1;
    private static float _nextSegmentCheckAt;
    private static float _lastTightenStep = -1f;
    private static RobotPawnController _parkedClimbot;
    private static bool _climbotOwesBelay;
    private static int _unparkedFrame;
    // The ghost lifeline this climber hangs and swings from while tied behind its owner.
    private static Lifeline _borrowedLifeline;
    private static bool _ropeCheckLogged;

    internal static bool HasSegments => _segments.Count > 0;

    /// <summary>True for the Climbot set aside while this climber is tied.</summary>
    internal static bool IsParkedClimbot(IntPtr robot)
        => robot != IntPtr.Zero && _parkedClimbot != null && _parkedClimbot.Pointer == robot;

    /// <summary>How far a tie reaches: Cairn's shared-rope length.</summary>
    internal static float TeamRopeMeters => TeamRopeLength(null);

    /// <summary>
    /// Builds and takes down segments to match the tie, then keeps each one taut. A rope is
    /// left at its length while a climber on it falls: that held length is the catch.
    /// </summary>
    internal static void TickSharedRope(int localId, Func<int, bool> isFalling)
    {
        var now = Time.unscaledTime;
        if (RopeLinkState.Version != _segmentsVersion || now >= _nextSegmentCheckAt)
        {
            _nextSegmentCheckAt = now + SegmentCheckSeconds;
            if (ReconcileSegments(localId)) _segmentsVersion = RopeLinkState.Version;
        }

        MaintainSegments(isFalling);
        ReturnBelayToClimbot();
    }

    /// <summary>
    /// Camp, a teleport, a loading screen or the session ending. The tie itself stays; the
    /// next frame of play builds the segments again.
    /// </summary>
    internal static void DetachAllSegments()
    {
        _segmentKeys.Clear();
        _segmentKeys.AddRange(_segments.Keys);
        foreach (var key in _segmentKeys) DetachSegment(key);
        _segmentsVersion = -1;
        SharedRopeLifelinePatch.ClearRedirect();
        _climbotOwesBelay |= _parkedClimbot != null;
        UnparkClimbot();
    }

    /// <summary>
    /// Every ghost is about to be destroyed. The segments they hold come down first, and the
    /// pitons made on their lifelines with them; both come back with the ghosts.
    /// </summary>
    internal static void LetGoOfGhosts()
    {
        if (HasSegments) DetachAllSegments();
        ReleaseGhostPitons();
    }

    /// <summary>One climber's ghost is about to be destroyed: they left the session.</summary>
    internal static void LetGoOfGhost(int playerId)
    {
        var holdsASegment = false;
        foreach (var key in _segments.Keys)
            holdsASegment |= key.Owner == playerId || key.Next == playerId;
        if (holdsASegment) DetachAllSegments();
        ForgetGhostRope(playerId);
    }

    /// <summary>
    /// A scene load: the objects under the segments may already be gone, so nothing is
    /// detached through them. A Climbot that survived the load is brought back.
    /// </summary>
    private static void ForgetSegments()
    {
        _segments.Clear();
        _segmentsVersion = -1;
        SharedRopeLifelinePatch.ClearRedirect();
        UnparkClimbot();
        _climbotOwesBelay = false;
        _borrowedLifeline = null;
    }

    /// <summary>The lifeline that holds the pitons of this climber's segment, local or ghost.</summary>
    internal static bool TryGetSegmentLifeline(int owner, out Lifeline lifeline)
    {
        lifeline = null;
        foreach (var segment in _segments.Values)
        {
            if (segment.Owner != owner || !segment.Attached) continue;
            lifeline = segment.OwnerLifeline;
            return lifeline != null;
        }

        return false;
    }

    private static bool ReconcileSegments(int localId)
    {
        _segmentKeys.Clear();
        _segmentKeys.AddRange(_segments.Keys);
        foreach (var key in _segmentKeys)
        {
            var segment = _segments[key];
            if (RopeLinkState.NextOf(key.Owner) != key.Next || !HoldersUnchanged(segment, localId))
                DetachSegment(key);
        }

        var complete = true;
        foreach (var (owner, next) in RopeLinkState.Links)
        {
            if (_segments.TryGetValue((owner, next), out var segment) && segment.Attached) continue;
            if (!TryBuildSegment(owner, next, localId, segment)) complete = false;
        }

        if (RopeLinkState.IsTied(localId)) ParkClimbot();
        // Climbot comes back once it can take the belay: awake while its climber falls or
        // lands, it would follow Cairn through moves it never saw begin.
        else if (_parkedClimbot != null) _climbotOwesBelay = true;

        RedirectLocalLifeline(localId);
        return complete;
    }

    private static bool TryResolveHolders(int owner, int next, int localId,
        out Harness ownerHarness, out Lifeline ownerLifeline, out LogicalRope rope, out Harness nextHarness)
    {
        ownerHarness = null;
        ownerLifeline = null;
        rope = null;
        nextHarness = null;
        if (owner == localId)
        {
            if (!TryGetLocalHarness(out ownerHarness)) return false;
            ownerLifeline = ownerHarness.PersonalLifeline;
            rope = ResolveTeamRope();
        }
        else
        {
            if (!RemotePlayerManager.TryGetGhostRopeHarness(owner, out var ghost)) return false;
            ownerHarness = ghost;
            ownerLifeline = ghost.Lifeline;
            rope = ghost.rope;
        }

        if (next == localId)
        {
            if (!TryGetLocalHarness(out nextHarness)) return false;
        }
        else if (RemotePlayerManager.TryGetGhostRopeHarness(next, out var ghost))
        {
            nextHarness = ghost;
        }

        return ownerHarness != null && ownerLifeline != null && rope != null && nextHarness != null;
    }

    /// <summary>The rope Cairn keeps on the local climber for its multiplayer mode.</summary>
    private static LogicalRope ResolveTeamRope()
    {
        try
        {
            return PawnManager.Instance?.PawnControllerSwitcher?.netplayData?.netplayExtraRope;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.resolve-team-rope", exception);
            return null;
        }
    }

    private static bool HoldersUnchanged(Segment segment, int localId)
    {
        if (!TryResolveHolders(segment.Owner, segment.Next, localId,
                out var ownerHarness, out var lifeline, out var rope, out var nextHarness))
            return false;
        return ownerHarness.Pointer == segment.OwnerHarness?.Pointer
               && lifeline.Pointer == segment.OwnerLifeline?.Pointer
               && rope.Pointer == segment.Rope?.Pointer
               && nextHarness.Pointer == segment.NextHarness?.Pointer;
    }

    /// <summary>
    /// A rope that was off is switched on and attached a frame later, once it has woken up.
    /// False while the segment is not attached yet.
    /// </summary>
    private static bool TryBuildSegment(int owner, int next, int localId, Segment segment)
    {
        try
        {
            if (!TryResolveHolders(owner, next, localId,
                    out var ownerHarness, out var lifeline, out var rope, out var nextHarness))
            {
                if (_segmentMissLogged.Add((owner, next)))
                    ModLog.Info($"[Rope] Waiting for both harnesses and the rope of segment {owner}->{next}.");
                return false;
            }

            if (segment == null)
            {
                segment = new Segment
                {
                    Owner = owner,
                    Next = next,
                    LocalOwner = owner == localId,
                    Rope = rope,
                    OwnerLifeline = lifeline,
                    OwnerHarness = ownerHarness,
                    NextHarness = nextHarness,
                };
                _segments[(owner, next)] = segment;
            }

            if (!rope.gameObject.activeSelf)
            {
                rope.gameObject.SetActive(true);
                segment.ActivatedFrame = Time.frameCount;
                return false;
            }

            if (Time.frameCount <= segment.ActivatedFrame) return false;
            if (!rope.IsInitialized) rope.ForceInitialize();
            if (!rope.IsInitialized) return false;

            AttachSegment(segment);
            _segmentMissLogged.Remove((owner, next));
            return segment.Attached;
        }
        catch (Exception exception)
        {
            ModLog.Warning($"[Rope] Segment {owner}->{next} could not be tied: {GameInterop.FirstLine(exception.Message)}");
            return false;
        }
    }

    private static void AttachSegment(Segment segment)
    {
        var rope = segment.Rope;
        var lifeline = segment.OwnerLifeline;
        var previous = lifeline.securingRope;
        if (segment.LocalOwner)
        {
            // Climbot's rope stops answering once Climbot is put away, so its quickdraws come
            // off first. One left behind is clipped again after the untie, and Cairn trips on
            // that copy every frame once Climbot has collected the piton.
            MoveQuickdraws(lifeline, previous, null);
            // Climbot writes its own rope back on the lifeline while it runs.
            ParkClimbot();
        }

        if (previous == null || previous.Pointer != rope.Pointer) lifeline.securingRope = rope;
        var maximum = TeamRopeLength(rope);
        rope.MaxLengthMeters = maximum;
        rope.AttachTo(segment.OwnerHarness.Cast<IRopeHolder>(), RopeSide.End, true);
        rope.AttachTo(segment.NextHarness.Cast<IRopeHolder>(), RopeSide.Begin, true);
        rope.RequestSetLength(InitialSegmentLength(segment, maximum), true, false);
        MoveQuickdraws(lifeline, previous, rope);
        rope.SetVisible(true, false);
        segment.Attached = true;
        LogRopeCheck(segment, maximum);
        ModLog.Info($"[Rope] Segment {segment.Owner}->{segment.Next} tied"
                    + (segment.LocalOwner ? " on this climber's rope." : " on the ghost's rope."));
    }

    private static void DetachSegment((int Owner, int Next) key)
    {
        if (!_segments.Remove(key, out var segment)) return;
        try
        {
            var rope = segment.Rope;
            if (rope == null) return;
            var lifeline = segment.OwnerLifeline;
            // A climber the untie left hanging keeps the swing until they stand steady.
            if (!PartnerFallPenalty.IsSuspendedOnRope(CurrentModuleName())) EndLeftoverSwing(lifeline);
            // The rope may be tied again later: it keeps no quickdraw it would be given twice.
            // Climbot clips this climber's pitons back on its own rope once they are untied.
            if (segment.Attached) MoveQuickdraws(lifeline, rope, null);
            var climbotRope = segment.LocalOwner ? ResolveClimbotRope() : null;
            if (lifeline != null && climbotRope != null) lifeline.securingRope = climbotRope;
            if (segment.Attached && rope.IsInitialized) rope.DetachAll();
            rope.gameObject.SetActive(false);
            ModLog.Info($"[Rope] Segment {key.Owner}->{key.Next} untied.");
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.detach-segment", exception);
        }
    }

    /// <summary>
    /// Every piton on the owner's lifeline leaves <paramref name="from"/> and hangs on
    /// <paramref name="to"/>, when given, in the order it was placed, the way Cairn clips a
    /// piton it places on a shared rope.
    /// </summary>
    private static void MoveQuickdraws(Lifeline lifeline, LogicalRope from, LogicalRope to)
    {
        var placed = lifeline?.PlacedPitons;
        if (placed == null) return;
        var leaving = from != null && from.Pointer != to?.Pointer && from.IsInitialized;
        for (var i = 0; i < placed.Count; i++)
        {
            var quickdraw = placed[i]?.Piton?.Quickdraw;
            if (quickdraw == null) continue;
            try
            {
                if (leaving && from.IsAttached(quickdraw.Cast<IRopeHolder>())) from.ExternalRemoveQuickdraw(quickdraw);
                to?.RequestAddQuickdraw(quickdraw, true);
            }
            catch (Exception exception)
            {
                ModLog.SuppressedException("rope.move-quickdraw", exception);
            }
        }
    }

    private static void MaintainSegments(Func<int, bool> isFalling)
    {
        // Cairn applies a rope length in its physics step, and complains on every call made
        // anywhere else. A request waits for that step, and one per step is enough.
        var physicsStep = Time.fixedTime;
        var tighten = physicsStep != _lastTightenStep;
        _lastTightenStep = physicsStep;
        foreach (var segment in _segments.Values)
        {
            if (!segment.Attached) continue;
            if (segment.Rope == null || segment.OwnerHarness == null || segment.NextHarness == null)
            {
                // A ghost went away under the rope. Rebuild on the next pass.
                _segmentsVersion = -1;
                _nextSegmentCheckAt = 0f;
                continue;
            }

            try
            {
                FollowGhostSkeleton(segment.OwnerHarness);
                FollowGhostSkeleton(segment.NextHarness);
                if (tighten && !isFalling(segment.Owner) && !isFalling(segment.Next))
                    segment.Rope.RequestSetLength(0f, false, false);
            }
            catch (Exception exception)
            {
                ModLog.SuppressedException("rope.maintain-segment", exception);
            }
        }
    }

    /// <summary>
    /// A ghost harness can have its physics off while its skeleton is animated. The rope's
    /// pin must follow that skeleton marker, not a stale physics transform.
    /// </summary>
    private static void FollowGhostSkeleton(Harness harness)
    {
        if (harness.IsActivePhysics()) return;
        var marker = harness.skeletonAttachPointRoot;
        var collider = harness.GetAttachEnd();
        if (marker == null || collider == null) return;
        collider.transform.SetPositionAndRotation(marker.position, marker.rotation);
        var body = collider.GetComponent<Rigidbody>();
        if (body == null) return;
        body.position = marker.position;
        body.rotation = marker.rotation;
    }

    /// <summary>Cairn's own shared-rope length, so every machine ties the same rope.</summary>
    private static float TeamRopeLength(LogicalRope rope)
    {
        float configured = SharedRopeGamemode.SettingsType.Default.ropeLengthMeters;
        if (float.IsFinite(configured) && configured > 0f) return configured;
        var own = rope != null ? rope.MaxLengthMeters : 0f;
        return float.IsFinite(own) && own > 0f ? own : RopeTeamRopeFallbackMeters;
    }

    /// <summary>Only used when neither Cairn's setting nor the rope gives a length.</summary>
    private const float RopeTeamRopeFallbackMeters = 50f;

    /// <summary>The rope starts as long as the gap between the harnesses, as Cairn's tie does.</summary>
    private static float InitialSegmentLength(Segment segment, float maximum)
    {
        var gap = TryGetHarnessAttachPosition(segment.OwnerHarness, out var a)
                  && TryGetHarnessAttachPosition(segment.NextHarness, out var b)
            ? Vector3.Distance(a, b)
            : 0f;
        return Mathf.Clamp(gap, Networking.Authoritative.RopeRequests.LinkRangeMeters, maximum);
    }

    private static void LogRopeCheck(Segment segment, float maximum)
    {
        if (_ropeCheckLogged) return;
        _ropeCheckLogged = true;
        ModLog.Info($"[Rope] native check: owner={(segment.LocalOwner ? "local" : "ghost")} "
                    + $"rope={segment.Rope.GetIl2CppType()?.Name} lifeline=ok length={maximum:F0}m");
    }

    /// <summary>
    /// The climber at the end of a segment it does not own is secured by the owner's lifeline,
    /// as Cairn's mode does it. That lifeline is the owner's ghost here.
    /// </summary>
    private static void RedirectLocalLifeline(int localId)
    {
        var previous = RopeLinkState.PreviousOf(localId);
        if (previous <= 0 || RopeLinkState.NextOf(localId) > 0
            || !_segments.TryGetValue((previous, localId), out var segment) || !segment.Attached
            || !TryGetLocalHarness(out var harness))
        {
            SharedRopeLifelinePatch.ClearRedirect();
            return;
        }

        LendSwingPrefabs(harness.PersonalLifeline, segment.OwnerLifeline);
        SharedRopeLifelinePatch.Redirect(harness, segment.OwnerLifeline);
        _borrowedLifeline = segment.OwnerLifeline;
    }

    /// <summary>
    /// A climber caught on the rope hangs and swings from the lifeline that secures them, and
    /// Cairn builds that swing from two prefabs a ghost lifeline does not carry. Without them
    /// the hang never starts and fails on every frame after.
    /// </summary>
    private static void LendSwingPrefabs(Lifeline own, Lifeline owner)
    {
        if (own == null || owner == null) return;
        if (owner.swingPivotPrefab == null) owner.swingPivotPrefab = own.swingPivotPrefab;
        if (owner.swingExtremityPrefab == null) owner.swingExtremityPrefab = own.swingExtremityPrefab;
    }

    private static void ParkClimbot()
    {
        _climbotOwesBelay = false;
        if (_parkedClimbot != null) return;
        try
        {
            var robot = PawnManager.Instance?.ClimbingPawnController?.associatedRobotPawn;
            if (robot == null || !robot.gameObject.activeSelf) return;
            robot.gameObject.SetActive(false);
            _parkedClimbot = robot;
            ModLog.Info("[Rope] Climbot steps aside while this climber is tied.");
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.park-climbot", exception);
        }
    }

    private static void UnparkClimbot()
    {
        var robot = _parkedClimbot;
        if (robot == null) return;
        _parkedClimbot = null;
        try
        {
            robot.gameObject.SetActive(true);
            _unparkedFrame = Time.frameCount;
            ModLog.Info("[Rope] Climbot is back.");
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.unpark-climbot", exception);
        }
    }

    /// <summary>
    /// Climbot comes back from a tie the way a solo climb holds it: belaying, with every piton
    /// on this climber's lifeline clipped to its rope. Taking a piton off the team rope also
    /// takes it off the lifeline's own list, so without this Climbot ignores the recall, and
    /// Cairn's lifeline complains on every frame of the next climb. A Climbot still put away
    /// stays so until its climber is on the wall or on the ground.
    /// </summary>
    internal static void ReturnBelayToClimbot()
    {
        if (!_climbotOwesBelay) return;
        try
        {
            var pawn = ResolveLocalClimbController();
            var robot = pawn?.associatedRobotPawn;
            var lifeline = TryGetLifeline();
            if (robot == null || lifeline == null) return;
            var placed = lifeline.PlacedPitons;
            var step = ClimbotReturnPolicy.Decide(
                LocalFooting(),
                PartnerFallSession.DropPending,
                placed != null && placed.Count > 0,
                robot.CurrentState == RobotPawnController.State.Idle);
            if (step == ClimbotReturn.NotYet) return;
            UnparkClimbot();
            // Its rope takes a frame to come back once Climbot is switched on: a clip made
            // before then cannot be unclipped when Climbot collects the piton.
            if (!robot.gameObject.activeInHierarchy || Time.frameCount <= _unparkedFrame) return;
            _climbotOwesBelay = false;
            EndLeftoverSwing(lifeline);
            EndLeftoverSwing(_borrowedLifeline);
            _borrowedLifeline = null;
            if (step == ClimbotReturn.Nothing) return;

            // A wait from before the tie counts none of the pitons placed since. Climbot ends
            // it the way Cairn does when its climber goes back on the wall, then waits again
            // below with them.
            if (robot.WaitingForRecall)
                robot.OnModeChange(PawnControllerSwitcher.Mode.Walking, PawnControllerSwitcher.Mode.Climbing);
            if (robot.CurrentState != RobotPawnController.State.SecuringClimber)
                robot.GoToState(RobotPawnController.State.SecuringClimber, true);
            var rope = robot.GetRope();
            if (rope == null) return;
            if (lifeline.securingRope?.Pointer != rope.Pointer) lifeline.securingRope = rope;
            var clipped = ClipPlacedPitons(lifeline, rope, pawn);
            var waits = step == ClimbotReturn.BelayAndWaitForRecall;
            if (waits) robot.OnModeChange(PawnControllerSwitcher.Mode.Climbing, PawnControllerSwitcher.Mode.Walking);
            ModLog.Info($"[Rope] Climbot belays again through {clipped} piton(s)"
                        + (waits ? " and waits for the recall." : "."));
        }
        catch (Exception exception)
        {
            _climbotOwesBelay = false;
            UnparkClimbot();
            ModLog.Warning("[Rope] Climbot could not take the belay back: " + GameInterop.FirstLine(exception.Message));
        }
    }

    /// <summary>
    /// A hang the untie cut short leaves Cairn's swing pivot on the lifeline it hung from: this
    /// climber's own, or the ghost lifeline it borrowed. Cairn takes a swing down only when a
    /// hang ends on its rope. Left up, the lifeline complains or throws on it every frame once
    /// no securing piton is left. It comes down with the rope, or once the climber stands
    /// steady when the untie found them still on a rope.
    /// </summary>
    private static void EndLeftoverSwing(Lifeline lifeline)
    {
        if (lifeline == null || !lifeline.SwingHasPivotAndExtremity()) return;
        lifeline.SwingUnspawnCurrentPivotAndExtremity();
        ModLog.Info("[Rope] A swing cut short by the untie is taken down.");
    }

    /// <summary>
    /// Clips, through Cairn's own call, every piton the lifeline holds but no longer counts. A
    /// quickdraw the rope still holds comes off it first, so the rope never holds it twice.
    /// </summary>
    private static int ClipPlacedPitons(Lifeline lifeline, LogicalRope rope, ClimbingV2PawnController pawn)
    {
        var clipped = 0;
        var placed = lifeline.PlacedPitons;
        for (var i = 0; placed != null && i < placed.Count; i++)
        {
            var piton = placed[i]?.Piton;
            if (piton == null || lifeline.AttachedPitonsContains(piton)) continue;
            var quickdraw = piton.Quickdraw;
            if (quickdraw != null && rope.IsAttached(quickdraw.Cast<IRopeHolder>())) rope.ExternalRemoveQuickdraw(quickdraw);
            lifeline.AttachToPiton(piton, pawn, true);
            clipped++;
        }

        return clipped;
    }

    private static LogicalRope ResolveClimbotRope()
    {
        try
        {
            return PawnManager.Instance?.ClimbingPawnController?.associatedRobotPawn?.GetRope();
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.resolve-climbot-rope", exception);
            return null;
        }
    }
}
