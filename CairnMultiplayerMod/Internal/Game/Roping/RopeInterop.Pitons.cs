using System;
using System.Collections.Generic;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Players;
using CairnMultiplayerMod.Internal.Networking;
using Il2Cpp;
using Il2CppTheGameBakers.Cairn;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// Pitons live on the lifeline of the climber who owns their segment, as in Cairn's
/// shared-rope mode: on this climber's own lifeline, or on a ghost's lifeline for a
/// segment another climber owns. Each lifeline has its own tracker. A piton placed or
/// taken here is reported to the host, which tells everyone else.
/// </summary>
internal static partial class RopeInterop
{
    private static Il2Cpp.Lifeline _lifelineCached;
    private static int _lastLifelineSearchFrame;
    private static readonly LocalPitonIds _pitonIds = new();
    private static readonly PitonSync _pitons = new(_pitonIds);
    private static readonly Func<IntPtr, bool> OwnLifelineTracks = pointer => _pitons.Tracks(pointer);
    private static readonly Dictionary<int, GhostPitonSync> _ghostPitons = new();
    private static readonly List<int> _ghostOwners = new();
    private static readonly List<IntPtr> _ghostPointers = new();
    private static readonly List<PlacedPiton> _placedPitons = new();
    private static readonly List<ServerPitonPlaced> LinkReplay = new();
    private static readonly HashSet<IntPtr> _pitonPointers = new();
    private static readonly HashSet<IntPtr> _pitonPointersAfterSpawn = new();
    // A refused native removal is tried again, but not every frame.
    private static readonly Dictionary<IntPtr, float> _detachRetryAt = new();
    private const float DetachRetrySeconds = 2f;
    /// <summary>One Info line per process so MelonLoader shows the save-flag gap without spam.</summary>
    private static bool _loggedRemoteSaveFlags;
    private static float _lastPitonCheckErrorLogAt;
    private const float PitonCheckErrorLogIntervalSeconds = 5f;
    private static Il2Cpp.ClimbingV2PawnController _localClimbControllerCached;
    private static readonly List<RecoveryTarget> _recoveryTargets = new();
    private static readonly List<PitonRecoveryPolicy.Candidate> _recoveryCandidates = new();
    private static readonly HashSet<IntPtr> _recoverySeen = new();
    private static readonly Key TakeKey = Enum.Parse<Key>(PitonRecoverySession.TakeKeyName);
    private static float _dpadUpPressedAt = -1f;

    private struct RecoveryTarget
    {
        internal Il2Cpp.Piton Piton;
        internal Il2Cpp.Lifeline Lifeline;
        internal int RopeOwner;
    }

    internal static void ResetCaches()
    {
        // Scene callbacks may arrive after native objects were destroyed; never invoke
        // native removal through references belonging to the previous scene here. Piton
        // identities are not dropped either: whether a lifeline survived is only known
        // once it resolves again, and its tracker decides it then.
        _lifelineCached = null;
        _lastLifelineSearchFrame = 0;
        _detachRetryAt.Clear();
        _localClimbControllerCached = null;
        ForgetSegments();
    }

    /// <summary>Leaving the session: the other climbers' pitons come off every lifeline here.</summary>
    internal static void ClearRemotePitons()
    {
        try
        {
            var lifeline = TryGetLifeline();
            if (lifeline != null && TryCollectPitonPointers(lifeline, _pitonPointers))
            {
                foreach (var pointer in new List<IntPtr>(_pitons.RemotePointers))
                    if (_pitonPointers.Contains(pointer)) TryRemoveFromLifeline(lifeline, pointer, destroy: true);
            }
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.clear-remote-pitons", exception);
        }

        _pitons.ForgetSession();
        ReleaseGhostPitons();
        _ghostPitons.Clear();
        _detachRetryAt.Clear();
    }

    /// <summary>
    /// The ghosts are about to go: camp, or a climber leaving. The pitons made on their
    /// lifelines are taken down with them, and come back on the rebuilt ghosts.
    /// </summary>
    internal static void ReleaseGhostPitons()
    {
        foreach (var pair in _ghostPitons) ReleaseGhostPitons(pair.Key, pair.Value);
    }

    /// <summary>The rope's owner left: their ghost goes, and the pitons on it with it.</summary>
    internal static void ForgetGhostRope(int owner)
    {
        if (!_ghostPitons.Remove(owner, out var sync)) return;
        ReleaseGhostPitons(owner, sync);
    }

    /// <summary>True when the owner's segment runs through at least one piton.</summary>
    internal static bool SegmentHasPitons(int owner)
    {
        var lifeline = owner == RopeTeamRoles.LocalPlayerId ? TryGetLifeline() : null;
        if (lifeline == null && !TryGetSegmentLifeline(owner, out lifeline)) return false;
        try
        {
            var placed = lifeline.PlacedPitons;
            return placed != null && placed.Count > 0;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.segment-pitons", exception);
            return false;
        }
    }

    private static void ReleaseGhostPitons(int owner, GhostPitonSync sync)
    {
        try
        {
            if (RemotePlayerManager.TryGetGhostRopeHarness(owner, out var ghost)
                && TryCollectPitonPointers(ghost.Lifeline, _pitonPointers))
            {
                sync.CopyLivePointers(_ghostPointers);
                foreach (var pointer in _ghostPointers)
                    if (_pitonPointers.Contains(pointer)) TryRemoveFromLifeline(ghost.Lifeline, pointer, destroy: true);
            }
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.release-ghost-pitons", exception);
        }
        finally
        {
            _ghostPointers.Clear();
            sync.ForgetLifeline();
        }
    }

    /// <summary>Session wall gear a tracker still holds, on any lifeline.</summary>
    internal static bool IsTrackedSessionWallPiton(IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) return false;
        if (_pitons.TryGetId(pointer, out _, out _)) return true;
        foreach (var sync in _ghostPitons.Values)
            if (sync.Tracks(pointer)) return true;
        return false;
    }

    /// <summary>True when Save &amp; Quit should warn that wall pitons will not be kept.</summary>
    internal static bool HasTrackedSessionWallPitons()
    {
        foreach (var _ in _pitons.OwnPointers) return true;
        foreach (var _ in _pitons.RemotePointers) return true;
        foreach (var sync in _ghostPitons.Values)
            if (sync.Count > 0) return true;
        return false;
    }

    /// <summary>
    /// The host announced a piton. It goes to the tracker of the lifeline its segment owner
    /// holds, and is created on the next frame of play, so one announced during a load or a
    /// camp is not lost.
    /// </summary>
    internal static void KnowRemotePiton(ServerPitonPlaced placed, int localPlayerId)
    {
        var owner = placed.RopeOwnerId;
        if (owner <= 0 || owner == localPlayerId)
        {
            _pitons.Know(placed);
            return;
        }

        GhostPitonsOf(owner).Know(placed);
    }

    internal static void ForgetRemotePiton(uint pitonId)
    {
        ModLog.Info($"[Piton] The host withdrew piton #{pitonId}.");
        _pitons.Forget(pitonId);
        foreach (var sync in _ghostPitons.Values) sync.Forget(pitonId);
    }

    /// <summary>Another climber took up one of our pitons.</summary>
    internal static void ForgetOwnPiton(uint localId)
    {
        ModLog.Info($"[Piton] Another climber took up own piton {localId}.");
        _pitons.TakenByOther(localId);
        foreach (var sync in _ghostPitons.Values) sync.TakenByOther(localId);
    }

    private static GhostPitonSync GhostPitonsOf(int owner)
    {
        if (_ghostPitons.TryGetValue(owner, out var sync)) return sync;
        sync = new GhostPitonSync(owner, _pitonIds);
        _ghostPitons[owner] = sync;
        return sync;
    }

    internal static bool TryGetPitonReference(Il2Cpp.Lifeline lifeline, Il2Cpp.Piton piton, int localPlayer,
        out int owner, out uint sourceId)
    {
        owner = -1; sourceId = 0;
        return lifeline != null && lifeline == _lifelineCached && piton != null
            && lifeline.PlacedPitons != null && lifeline.PlacedPitons.Count <= 128
            && TryCollectPitonPointers(lifeline, _pitonPointers) && _pitonPointers.Contains(piton.Pointer)
            && _pitons.TryGetReference(piton.Pointer, localPlayer, Time.unscaledTime, out owner, out sourceId);
    }

    internal static bool TryResolvePitonReference(Il2Cpp.Lifeline lifeline, int owner, uint sourceId, int localPlayer,
        out Il2Cpp.Piton piton)
    {
        piton = null;
        if (lifeline == null || lifeline != _lifelineCached || lifeline.PlacedPitons == null || lifeline.PlacedPitons.Count > 128
            || !_pitons.TryResolveReference(owner, sourceId, localPlayer, Time.unscaledTime, out var pointer)
            || !TryCollectPitonPointers(lifeline, _pitonPointers) || !_pitonPointers.Contains(pointer)) return false;
        piton = new Il2Cpp.Piton(pointer);
        return true;
    }

    /// <summary>This climber's own lifeline, never the one the shared-rope redirect answers with.</summary>
    public static Il2Cpp.Lifeline TryGetLifeline()
    {
        if (_lifelineCached != null) return _lifelineCached;
        if (_lastLifelineSearchFrame != 0 && Time.frameCount - _lastLifelineSearchFrame < 30) return null;
        _lastLifelineSearchFrame = Time.frameCount;

        try
        {
            var mcGameObject = Players.LocalPlayerInterop.TryGetMCGameObject();
            _lifelineCached = mcGameObject?.GetComponent<Il2Cpp.Lifeline>()
                              ?? mcGameObject?.GetComponentInChildren<Il2Cpp.Lifeline>(true);
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.resolve-lifeline", exception);
        }

        return _lifelineCached;
    }

    /// <summary>
    /// One pass per frame of play: read what each lifeline holds, let its tracker decide,
    /// carry out the native part and tell the host the rest.
    /// </summary>
    internal static void SyncPitons(NetworkManager network)
    {
        var lifeline = TryGetLifeline();
        if (lifeline == null || network == null ||
            !CairnMultiplayer.Api.MultiplayerApi.Runtime.Context.PitonSync)
        {
            PitonRecoverySession.HideTip();
            return;
        }

        try
        {
            double now = Time.unscaledTime;
            var local = network.LocalPlayerId;
            RopeTeamRoles.SetLocalPlayer(local);
            _pitons.OnLifeline(lifeline.Pointer, now);
            TickPitonRecovery(lifeline, local);

            System.Numerics.Vector3? localPosition = null;
            if (Players.LocalPlayerInterop.TryGetPose(out var pose, out _))
                localPosition = new System.Numerics.Vector3(pose.x, pose.y, pose.z);

            SyncOwnLifeline(network, lifeline, local, localPosition, now);
            SyncGhostLifelines(network, local, localPosition, now);
        }
        catch (Exception ex)
        {
            // Rate-limited: the list can be transiently inconsistent (reload, pickup),
            // no point drowning the log + weighing down the frame with IL2CPP stack traces.
            var now = Time.unscaledTime;
            if (now - _lastPitonCheckErrorLogAt >= PitonCheckErrorLogIntervalSeconds)
            {
                _lastPitonCheckErrorLogAt = now;
                ModLog.Warning($"[Piton] Sync failed (rate-limited): {ex.GetType().Name}: {GameInterop.FirstLine(ex.Message)}");
            }
        }
    }

    private static void SyncOwnLifeline(NetworkManager network, Il2Cpp.Lifeline lifeline, int local,
        System.Numerics.Vector3? localPosition, double now)
    {
        if (!TryCollectPlacedPitons(lifeline, OwnLifelineTracks)) return;
        _pitons.SpawnReplicas = RopeTeamRoles.RulesArmed;
        _pitons.ClimbotCollecting = _pitons.RemoteCount > 0 && !PitonRecoverySession.SuppressesClimbot
                                    && LocalClimbotCollecting();
        var actions = _pitons.Reconcile(_placedPitons, localPosition, now);
        if (actions.IsEmpty) return;
        foreach (var pointer in actions.Strip) StripWhenAllowed(lifeline, pointer);
        foreach (var placed in actions.Spawn)
        {
            if (TrySpawnPiton(lifeline, placed, _pitons.Ignore, out var spawned))
                _pitons.Spawned(placed.PitonId, spawned);
            else
                _pitons.SpawnFailed(placed.PitonId, now);
        }

        foreach (var (localId, pointer) in actions.Announce) AnnounceLocalPiton(network, localId, pointer, local, out _);
        foreach (var localId in actions.Removed)
        {
            network.SendPitonRemoved(localId);
            ModLog.Info($"[Piton] Own piton {localId} left the wall.");
        }

        foreach (var pitonId in actions.Recovered)
        {
            network.SendPitonRecovered(pitonId);
            ModLog.Info($"[Piton] Took up piton #{pitonId}" + (_pitons.ClimbotCollecting ? " through Climbot." : "."));
        }
    }

    /// <summary>The local Climbot is walking the rope to collect, as Cairn reports it.</summary>
    private static bool LocalClimbotCollecting()
    {
        try
        {
            var robot = PawnManager.Instance?.ClimbingPawnController?.associatedRobotPawn;
            return robot != null && robot.IsRecoveringQuickdraw;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.climbot-collecting", exception);
            return false;
        }
    }

    /// <summary>
    /// The ghosts' lifelines. The climber this one is tied right behind always gets a
    /// tracker, so a piton placed on their rope here is seen even before any arrives.
    /// </summary>
    private static void SyncGhostLifelines(NetworkManager network, int local,
        System.Numerics.Vector3? localPosition, double now)
    {
        var tiedBehind = RopeLinkState.PreviousOf(local);
        if (tiedBehind > 0) GhostPitonsOf(tiedBehind);

        _ghostOwners.Clear();
        _ghostOwners.AddRange(_ghostPitons.Keys);
        foreach (var owner in _ghostOwners)
        {
            if (!RemotePlayerManager.TryGetGhostRopeHarness(owner, out var ghost)) continue;
            var lifeline = ghost.Lifeline;
            if (lifeline == null) continue;
            SyncGhostLifeline(network, _ghostPitons[owner], lifeline, owner == tiedBehind, local, localPosition, now);
        }
    }

    private static void SyncGhostLifeline(NetworkManager network, GhostPitonSync sync, Il2Cpp.Lifeline lifeline,
        bool tiedBehind, int local, System.Numerics.Vector3? localPosition, double now)
    {
        sync.OnLifeline(lifeline.Pointer);
        sync.SpawnReplicas = RopeTeamRoles.RulesArmed;
        if (!TryCollectPlacedPitons(lifeline, sync.TracksPointer)) return;
        var actions = sync.Reconcile(_placedPitons, localPosition, tiedBehind, now);
        if (actions.IsEmpty) return;
        foreach (var pointer in actions.Strip) StripWhenAllowed(lifeline, pointer);
        foreach (var (own, id, placed) in actions.Spawn)
        {
            if (TrySpawnPiton(lifeline, placed, sync.Ignore, out var spawned)) sync.Spawned(own, id, spawned);
            else sync.SpawnFailed(own, id, now);
        }

        foreach (var (localId, pointer) in actions.Announce)
        {
            if (AnnounceLocalPiton(network, localId, pointer, sync.RopeOwnerId, out var sent))
                sync.RecordOwn(localId, AsHostRecord(sent, local));
        }

        foreach (var localId in actions.Removed)
        {
            network.SendPitonRemoved(localId);
            ModLog.Info($"[Piton] Own piton {localId} left player {sync.RopeOwnerId}'s rope.");
        }

        foreach (var pitonId in actions.Recovered)
        {
            network.SendPitonRecovered(pitonId);
            ModLog.Info($"[Piton] Took up piton #{pitonId} from player {sync.RopeOwnerId}'s rope.");
        }
    }

    private static ServerPitonPlaced AsHostRecord(ClientPitonPlaced sent, int local) => new()
    {
        FromPlayerId = local,
        SourcePitonId = sent.PitonId,
        PosX = sent.PosX,
        PosY = sent.PosY,
        PosZ = sent.PosZ,
        RotX = sent.RotX,
        RotY = sent.RotY,
        RotZ = sent.RotZ,
        RotW = sent.RotW,
        Quality = sent.Quality,
        PitonHp = sent.PitonHp,
        ItemId = sent.ItemId,
        RopeOwnerId = sent.RopeOwnerId,
    };

    /// <summary>
    /// Offers the nearest piton on a rope this climber may take from. The tail of a rope and
    /// a free climber take it into the bag; a climber in the middle passes it to the other
    /// segment. A take happens before the reconcile, so the same frame reports it.
    /// </summary>
    private static void TickPitonRecovery(Il2Cpp.Lifeline lifeline, int local)
    {
        if (!PitonRecoverySession.TeamPitonRules
            || InputCaptureState.IsKeyboardCaptured
            || MultiplayerPausePatch.IsPauseMenuActive)
        {
            _dpadUpPressedAt = -1f;
            PitonRecoverySession.HideTip();
            return;
        }

        var dpadUpTapped = DpadUpTapped();
        if (!TryGetClimberPosition(out var origin))
        {
            PitonRecoverySession.HideTip();
            return;
        }

        var passing = RopeTeamRoles.LocalRole == RopeRole.Middle;
        if (!passing && !RopeTeamRoles.AllowsTake)
        {
            PitonRecoverySession.HideTip();
            return;
        }

        var pose = ReadLocal().Status;
        try
        {
            OfferLifeline(lifeline, local, local, pose, passing);
            foreach (var pair in _ghostPitons)
            {
                if (!RopeChainRules.MayTakeFromRopeOf(local, pair.Key, RopeLinkState.Links)) continue;
                if (!RemotePlayerManager.TryGetGhostRopeHarness(pair.Key, out var ghost)) continue;
                OfferLifeline(ghost.Lifeline, pair.Key, local, pose, passing);
            }

            var choice = PitonRecoveryPolicy.Choose(_recoveryCandidates, origin);
            switch (choice.Decision)
            {
                case PitonRecoveryPolicy.Decision.Take:
                    PitonRecoverySession.ShowTip(passing ? PitonRecoverySession.PassText : PitonRecoverySession.TakeText);
                    if (RecoveryPressed(dpadUpTapped))
                    {
                        var target = _recoveryTargets[choice.Index];
                        if (passing) TryPassPiton(target, local);
                        else TryTakePiton(target, origin);
                    }

                    break;
                case PitonRecoveryPolicy.Decision.BagFull when !passing:
                    RopeClipPrompt.Hide(PitonRecoverySession.TakeId);
                    PitonRecoverySession.Show(PitonRecoverySession.BagFullText);
                    break;
                default:
                    PitonRecoverySession.HideTip();
                    break;
            }
        }
        finally
        {
            _recoveryTargets.Clear();
            _recoveryCandidates.Clear();
            _recoverySeen.Clear();
        }
    }

    /// <summary>
    /// The pitons on one lifeline. A climber in the middle only sees the two segments it is
    /// tied into; a piton held by the rope cannot be taken by the climber hanging on it.
    /// </summary>
    private static void OfferLifeline(Il2Cpp.Lifeline lifeline, int ropeOwner, int local, PartnerPose pose, bool passing)
    {
        var placed = lifeline?.PlacedPitons;
        if (placed == null) return;
        if (passing && ropeOwner != local && ropeOwner != RopeLinkState.PreviousOf(local)) return;

        for (var i = 0; i < placed.Count; i++)
        {
            var piton = placed[i]?.Piton;
            if (piton == null || piton.Pointer == IntPtr.Zero || piton.ItemId.value == 0) continue;
            if (!_recoverySeen.Add(piton.Pointer)) continue;
            if (IsOffBelay(lifeline, piton) || !TryGetPitonPosition(piton, out var position)) continue;
            var held = false;
            if (pose == PartnerPose.Hanging)
            {
                try
                {
                    held = lifeline.IsPitonCriticalForLifeline(piton);
                }
                catch (Exception exception)
                {
                    ModLog.SuppressedException("rope.piton-recovery-scan", exception);
                    continue;
                }
            }

            _recoveryTargets.Add(new RecoveryTarget { Piton = piton, Lifeline = lifeline, RopeOwner = ropeOwner });
            _recoveryCandidates.Add(new PitonRecoveryPolicy.Candidate(
                position, PitonRecoveryPolicy.RefusesHeldPiton(pose, held), passing || BagCanTake(piton)));
        }
    }

    private static bool RecoveryPressed(bool dpadUpTapped)
    {
        var keyboard = Keyboard.current;
        return dpadUpTapped || (keyboard != null && keyboard[TakeKey].wasPressedThisFrame);
    }

    /// <summary>
    /// D-pad up places a piton when held. A short release takes one instead.
    /// View/Share and the left trigger keep their own chords on this button.
    /// </summary>
    private static bool DpadUpTapped()
    {
        var pad = Gamepad.current;
        if (pad == null)
        {
            _dpadUpPressedAt = -1f;
            return false;
        }

        var cancel = pad.selectButton.isPressed || pad.leftTrigger.ReadValue() > 0.5f;
        return PitonTakeTap.Advance(ref _dpadUpPressedAt, pad.dpad.up.isPressed, cancel,
            Time.unscaledTime, PitonTakeTap.MaxSeconds);
    }

    private static bool BagCanTake(Il2Cpp.Piton piton)
    {
        try
        {
            var manager = InventoryManager.Instance;
            return manager != null && manager.CanPutItemParts(StorageRequest(piton.ItemId));
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.piton-recovery-bag", exception);
            return false;
        }
    }

    private static InventoryStorageRequest StorageRequest(Il2Cpp.InventoryItemStringId itemId)
        => new(itemId, 1, contentItemId: default, warmForSeconds: 0, lootTarget: LootTarget.Aava,
            bagMode: BagSearchMode.BottomUp, printErrors: false, displayToasts: false);

    /// <summary>
    /// Cairn's own recovery on a shared rope: the quickdraw leaves the rope, the piton leaves
    /// the lifeline, the hardware is destroyed and one piton goes into the bag.
    /// </summary>
    private static void TryTakePiton(RecoveryTarget target, System.Numerics.Vector3 climber)
    {
        var piton = target.Piton;
        if (piton == null || piton.Pointer == IntPtr.Zero) return;
        if (!TryGetPitonPosition(piton, out var pitonPosition)
            || PitonRecoveryPolicy.Choose(
                new[] { new PitonRecoveryPolicy.Candidate(pitonPosition, false, true) }, climber).Decision
            != PitonRecoveryPolicy.Decision.Take)
            return;

        var itemId = piton.ItemId;
        var pointer = piton.Pointer;
        MarkTaken(target, pointer);
        if (!TryRemoveFromLifeline(target.Lifeline, pointer, destroy: true))
        {
            ModLog.Warning("[Piton] The piton stayed on the wall");
            return;
        }

        try
        {
            var manager = InventoryManager.Instance;
            var response = manager?.PutItemParts(StorageRequest(itemId));
            if (response == null || !response.CompleteSuccess)
                ModLog.Warning("[Piton] The wall released a piton the backpack did not accept");
        }
        catch (Exception exception)
        {
            ModLog.Warning($"[Piton] Could not store a recovered piton: {exception.Message}");
        }
    }

    /// <summary>
    /// The climber in the middle moves a piton from one of its segments to the other, so
    /// the rope behind them runs through it too. The trackers report it as a take from one
    /// rope and a placement on the other; the bag does not change.
    /// </summary>
    private static void TryPassPiton(RecoveryTarget target, int local)
    {
        var piton = target.Piton;
        if (piton == null || piton.Pointer == IntPtr.Zero) return;
        var destinationOwner = target.RopeOwner == local ? RopeLinkState.PreviousOf(local) : local;
        if (!TryGetPassDestination(destinationOwner, local, out var destination))
        {
            ModLog.Info("[Piton] The other segment is not tied yet; the piton stays.");
            return;
        }

        Vector3 position;
        Quaternion rotation;
        PitonExecutionQuality quality;
        int hp;
        InventoryItemStringId itemId;
        try
        {
            var transform = piton.transform;
            position = transform.position;
            rotation = transform.rotation;
            quality = piton.executionQuality;
            hp = piton.pitonHp;
            itemId = piton.ItemId;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.pass-piton-read", exception);
            return;
        }

        var pointer = piton.Pointer;
        MarkTaken(target, pointer);
        if (!TryRemoveFromLifeline(target.Lifeline, pointer, destroy: true)) return;
        var placed = new ServerPitonPlaced
        {
            PosX = position.x, PosY = position.y, PosZ = position.z,
            RotX = rotation.x, RotY = rotation.y, RotZ = rotation.z, RotW = rotation.w,
            Quality = (byte)quality, PitonHp = hp, ItemId = itemId.value,
        };
        if (!TrySpawnPiton(destination, placed, _ => { }, out _))
            ModLog.Warning("[Piton] The passed piton could not be clipped on the other segment");
        else
            ModLog.Info($"[Piton] Passed a piton to player {destinationOwner}'s segment.");
    }

    private static bool TryGetPassDestination(int owner, int local, out Il2Cpp.Lifeline lifeline)
    {
        lifeline = null;
        if (owner <= 0) return false;
        if (owner == local)
        {
            lifeline = TryGetLifeline();
            return lifeline != null && RopeLinkState.NextOf(local) > 0;
        }

        return TryGetSegmentLifeline(owner, out lifeline);
    }

    private static void MarkTaken(RecoveryTarget target, IntPtr pointer)
    {
        if (target.RopeOwner == RopeTeamRoles.LocalPlayerId) _pitons.MarkTaken(pointer);
        else if (_ghostPitons.TryGetValue(target.RopeOwner, out var sync)) sync.MarkTaken(pointer);
    }

    /// <summary>
    /// Takes one piton off a lifeline the way Cairn does: off the rope first, then off the
    /// lifeline. The hardware is destroyed when nobody keeps it.
    /// </summary>
    private static bool TryRemoveFromLifeline(Il2Cpp.Lifeline lifeline, IntPtr pointer, bool destroy)
    {
        if (lifeline == null || pointer == IntPtr.Zero) return false;
        try
        {
            var piton = new Il2Cpp.Piton(pointer);
            if (piton == null) return false;
            var quickdraw = piton.Quickdraw;
            var rope = lifeline.securingRope;
            if (quickdraw != null && rope != null && rope.IsInitialized && rope.gameObject.activeInHierarchy)
                rope.ExternalRemoveQuickdraw(quickdraw);
            if (lifeline.pawn != null) lifeline.RemovePiton(piton);
            else ForgetPlacedPiton(lifeline, piton);
            if (destroy)
            {
                if (quickdraw != null) UnityEngine.Object.Destroy(quickdraw.gameObject);
                UnityEngine.Object.Destroy(piton.gameObject);
            }

            return true;
        }
        catch (Exception exception)
        {
            ModLog.Warning($"[Piton] Removing a piton failed: {GameInterop.FirstLine(exception.Message)}");
            return false;
        }
    }

    /// <summary>
    /// Cairn's <c>RemovePiton</c> starts from the climber the lifeline belongs to, and throws
    /// on a ghost lifeline, which has none. Its placed-piton record is dropped here instead,
    /// as <c>RemovePiton</c> would drop it.
    /// </summary>
    private static void ForgetPlacedPiton(Il2Cpp.Lifeline lifeline, Il2Cpp.Piton piton)
    {
        var placed = lifeline.PlacedPitons;
        if (placed == null) return;
        for (var i = placed.Count - 1; i >= 0; i--)
        {
            if (placed[i]?.Piton?.Pointer == piton.Pointer) placed.RemoveAt(i);
        }
    }

    /// <summary>
    /// Another climber took this piton, or the host withdrew it. The piton is already in
    /// their bag, so this climber does not gain one.
    /// </summary>
    private static void StripWhenAllowed(Il2Cpp.Lifeline lifeline, IntPtr pointer)
    {
        var now = Time.unscaledTime;
        if (_detachRetryAt.TryGetValue(pointer, out var retryAt) && now < retryAt) return;
        if (TryRemoveFromLifeline(lifeline, pointer, destroy: true))
        {
            _detachRetryAt.Remove(pointer);
            ModLog.Info("[Piton] A piton taken or withdrawn elsewhere came off the wall.");
        }
        else
        {
            _detachRetryAt[pointer] = now + DetachRetrySeconds;
        }
    }

    /// <summary>Where the climber is. The harness is on the body; the pawn root can lag behind it.</summary>
    private static bool TryGetClimberPosition(out System.Numerics.Vector3 position)
    {
        position = default;
        try
        {
            var harness = ResolveLocalHarness();
            if (harness != null && TryGetHarnessAttachPosition(harness, out var harnessPosition)
                && TryUsePosition(harnessPosition, out position))
                return true;

            var pawn = ResolveLocalClimbController();
            var body = pawn?.bodySkinnedMeshRenderer;
            if (body != null && TryUsePosition(body.bounds.center, out position)) return true;
            if (pawn != null && TryUsePosition(pawn.Position, out position)) return true;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.piton-recovery-climber", exception);
        }

        return LocalPlayerInterop.TryGetPose(out var pose, out _) && TryUsePosition(pose, out position);
    }

    /// <summary>The drawn piton. Its root transform can sit on the climber while the mesh stays in the rock.</summary>
    private static bool TryGetPitonPosition(Il2Cpp.Piton piton, out System.Numerics.Vector3 position)
    {
        position = default;
        try
        {
            var mesh = piton.pitonRenderer?.mr;
            if (mesh != null && TryUsePosition(mesh.bounds.center, out position)) return true;
            if (TryUsePosition(piton.quickdrawBeginRigidBody?.position ?? default, out position)) return true;
            if (TryUsePosition(piton.quickdrawEndRigidBody?.position ?? default, out position)) return true;
            if (TryUsePosition(piton.transform?.position ?? default, out position)) return true;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.piton-recovery-scan", exception);
        }

        return false;
    }

    private static bool IsOffBelay(Il2Cpp.Lifeline lifeline, Il2Cpp.Piton piton)
    {
        try
        {
            var offBelay = lifeline.OffBelayPiton;
            return offBelay != null && offBelay.Pointer != IntPtr.Zero && offBelay.Pointer == piton.Pointer;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.piton-recovery-scan", exception);
            return false;
        }
    }

    private static bool TryUsePosition(Vector3 world, out System.Numerics.Vector3 position)
    {
        position = default;
        if (!float.IsFinite(world.x) || !float.IsFinite(world.y) || !float.IsFinite(world.z) || world == Vector3.zero)
            return false;
        position = new System.Numerics.Vector3(world.x, world.y, world.z);
        return true;
    }

    /// <summary>
    /// Fills the frame's list. Positions are read only for pitons the tracker does not know
    /// yet: they are what tells two pitons apart, and reading them costs a native call each.
    /// </summary>
    private static bool TryCollectPlacedPitons(Il2Cpp.Lifeline lifeline, Func<IntPtr, bool> tracks)
    {
        _placedPitons.Clear();
        var placedPitons = lifeline.PlacedPitons;
        if (placedPitons == null) return false;

        for (var i = 0; i < placedPitons.Count; i++)
        {
            var piton = placedPitons[i]?.Piton;
            if (piton == null || piton.Pointer == IntPtr.Zero) continue;

            var position = default(System.Numerics.Vector3);
            if (!tracks(piton.Pointer))
            {
                // The list can briefly contain a destroyed entry during reload/removal.
                try
                {
                    var transform = piton.transform;
                    if (transform == null || transform.Pointer == IntPtr.Zero) continue;
                    var p = transform.position;
                    position = new System.Numerics.Vector3(p.x, p.y, p.z);
                }
                catch (Exception exception)
                {
                    ModLog.SuppressedException("rope.resolve-local-piton", exception);
                    continue;
                }
            }

            _placedPitons.Add(new PlacedPiton(piton.Pointer, position));
        }

        return true;
    }

    private static bool AnnounceLocalPiton(NetworkManager network, uint localId, IntPtr pointer, int ropeOwner,
        out ClientPitonPlaced sent)
    {
        sent = default;
        try
        {
            var piton = new Il2Cpp.Piton(pointer);
            var t = piton.transform;
            if (t == null || t.Pointer == IntPtr.Zero) return false;
            var position = t.position;
            var rotation = t.rotation;
            sent = new ClientPitonPlaced
            {
                PitonId = localId,
                PosX = position.x,
                PosY = position.y,
                PosZ = position.z,
                RotX = rotation.x,
                RotY = rotation.y,
                RotZ = rotation.z,
                RotW = rotation.w,
                Quality = (byte)piton.executionQuality,
                PitonHp = piton.pitonHp,
                ItemId = piton.ItemId.value,
                RopeOwnerId = ropeOwner,
            };
            network.SendPitonPlaced(sent);
            ModLog.Debug($"[Piton] Local piton #{localId} on player {ropeOwner}'s rope @ ({position.x:F1},{position.y:F1},{position.z:F1}) quality={sent.Quality} hp={sent.PitonHp} itemId={sent.ItemId}");
            return true;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.announce-local-piton", exception);
            return false;
        }
    }

    /// <summary>
    /// Creates a piton through Cairn's typed Lifeline API and clips its quickdraw on that
    /// lifeline's securing rope, as Cairn's shared-rope mode does. Passing the local climbing
    /// controller lets the game initialize its ClimbingSetting before the piton is visible to
    /// Lifeline.Update or save serialization. Anything else that appears is handed to
    /// <paramref name="ignore"/>.
    /// </summary>
    private static bool TrySpawnPiton(Il2Cpp.Lifeline lifeline, ServerPitonPlaced placed, Action<IntPtr> ignore,
        out IntPtr spawned)
    {
        spawned = IntPtr.Zero;
        var controller = ResolveLocalClimbController();
        if (controller == null || controller.Pointer == IntPtr.Zero)
        {
            ModLog.Warning("[Piton] Local ClimbingV2PawnController not found — cannot create a save-safe piton");
            return false;
        }

        if (!TryCollectPitonPointers(lifeline, _pitonPointers)) return false;

        LogicalQuickdraw quickdraw = null;
        try
        {
            quickdraw = lifeline.AddPiton(new Vector3(placed.PosX, placed.PosY, placed.PosZ),
                new Quaternion(placed.RotX, placed.RotY, placed.RotZ, placed.RotW),
                (Il2Cpp.PitonExecutionQuality)placed.Quality, placed.PitonHp,
                (Il2Cpp.InventoryItemStringId)placed.ItemId, controller);
        }
        catch (Exception ex)
        {
            ModLog.Error($"[Piton] Creating a piton failed: {ex.Message}");
        }

        // Native code may allocate and then throw: whatever appeared is accounted for.
        if (TryCollectPitonPointers(lifeline, _pitonPointersAfterSpawn))
        {
            foreach (var pointer in _pitonPointersAfterSpawn)
            {
                if (_pitonPointers.Contains(pointer)) continue;
                if (spawned == IntPtr.Zero) spawned = pointer;
                else ignore(pointer);
            }
        }

        if (spawned == IntPtr.Zero) return false;
        EnsureRemotePitonSaveFlags(spawned, placed.PitonId);
        ClipOnSecuringRope(lifeline, quickdraw);
        ModLog.Debug($"[Piton] Created piton #{placed.PitonId} for player {placed.RopeOwnerId}'s rope @ ({placed.PosX:F1},{placed.PosY:F1},{placed.PosZ:F1}) quality={placed.Quality} hp={placed.PitonHp}");
        return true;
    }

    /// <summary>A rope that is switched off gets the quickdraw when its segment is tied.</summary>
    private static void ClipOnSecuringRope(Il2Cpp.Lifeline lifeline, LogicalQuickdraw quickdraw)
    {
        if (quickdraw == null) return;
        try
        {
            var rope = lifeline.securingRope;
            if (rope != null && rope.IsInitialized && rope.gameObject.activeInHierarchy)
                rope.RequestAddQuickdraw(quickdraw, true);
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.clip-quickdraw", exception);
        }
    }

    /// <summary>
    /// Cairn's WriteToSavegame maps canBePickedUp / isPartOfPrefab to
    /// Savegame.World.PitonType. Remotes that stay unpickable write as Invalid and
    /// fail load. Flags only — do not AttachToPiton or stamp climb data here.
    /// </summary>
    private static void EnsureRemotePitonSaveFlags(IntPtr pitonPtr, uint pitonId)
    {
        if (pitonPtr == IntPtr.Zero) return;
        try
        {
            var piton = new Il2Cpp.Piton(pitonPtr);
            var wasPickable = piton.canBePickedUp;
            var wasPrefab = piton.isPartOfPrefab;
            var hasQuickdraw = false;
            try
            {
                var quickdraw = piton.Quickdraw;
                hasQuickdraw = quickdraw != null && quickdraw.Pointer != IntPtr.Zero;
            }
            catch (Exception exception)
            {
                ModLog.SuppressedException("rope.remote-piton-quickdraw", exception);
            }

            if (!piton.canBePickedUp)
                piton.canBePickedUp = true;
            if (piton.isPartOfPrefab)
                piton.isPartOfPrefab = false;

            var message = $"[Piton] Remote save flags #{pitonId}: was pickable={wasPickable} prefab={wasPrefab} quickdraw={hasQuickdraw}; " +
                          $"now pickable={piton.canBePickedUp} prefab={piton.isPartOfPrefab}";
            if (_loggedRemoteSaveFlags)
            {
                ModLog.Debug(message);
                return;
            }

            _loggedRemoteSaveFlags = true;
            ModLog.Info(message);
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.remote-piton-save-flags", exception);
        }
    }

    /// <summary>
    /// A new tie after camp has an empty book. The host sends the committed pitons again,
    /// and records the other climber's on this wall. A piton already live is only updated.
    /// </summary>
    internal static void ReplayPitonsOnLink(NetworkManager network, int otherClimber)
    {
        if (network == null || otherClimber <= 0) return;
        if (!network.ReplayPitonsForLink(otherClimber, LinkReplay)) return;
        foreach (var placed in LinkReplay)
            KnowRemotePiton(placed, network.LocalPlayerId);
    }

    /// <summary>
    /// Cairn plays the fall. With no piton between them, a neighbour's fall starts this one too.
    /// </summary>
    internal static void FallUnsecuredWithPartner()
    {
        var pawn = ResolveLocalClimbController();
        if (pawn == null) return;
        try
        {
            if (pawn.IsFalling || pawn.IsSecureFalling) return;
            StartUnsecuredFall(pawn, FallReason.Unknown);
        }
        catch (Exception ex)
        {
            ModLog.Warning("[RopeTeam] Cairn refused the unsecured fall: " + ex.Message);
        }
    }

    /// <summary>
    /// Cairn's fall from standing, the one a walking climber takes off a ledge: the climber
    /// goes down on the ground and gets up a moment later.
    /// </summary>
    internal static void PullOffFeet()
    {
        try
        {
            var pawns = Il2Cpp.PawnManager.Instance;
            var walker = pawns?.WalkingPawnController;
            if (walker == null || pawns.CurrentMode != PawnControllerSwitcher.Mode.Walking) return;
            var position = walker.transform.position;
            pawns.PawnControllerSwitcher.TriggerFall(
                FallReason.Unknown, false, new Il2CppSystem.Nullable<Vector3>(position), null);
            ModLog.Info("[RopeTeam] A neighbour's fall pulled this climber off their feet.");
        }
        catch (Exception ex)
        {
            ModLog.Warning("[RopeTeam] Cairn refused the fall from standing: " + ex.Message);
        }
    }

    private static Il2Cpp.ClimbingV2PawnController ResolveLocalClimbController()
    {
        if (_localClimbControllerCached != null) return _localClimbControllerCached;
        try
        {
            _localClimbControllerCached = Il2Cpp.PawnManager.Instance?.ClimbingPawnController;
            if (_localClimbControllerCached != null)
                ModLog.Debug("[Piton] Local ClimbingV2PawnController resolved");
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.resolve-climbing-controller", exception);
        }
        return _localClimbControllerCached;
    }

    private static bool TryCollectPitonPointers(Il2Cpp.Lifeline lifeline, HashSet<IntPtr> pointers)
    {
        pointers.Clear();
        var placedPitons = lifeline?.PlacedPitons;
        if (placedPitons == null) return false;

        for (var i = 0; i < placedPitons.Count; i++)
        {
            var piton = placedPitons[i]?.Piton;
            if (piton != null && piton.Pointer != IntPtr.Zero)
                pointers.Add(piton.Pointer);
        }

        return true;
    }
}
