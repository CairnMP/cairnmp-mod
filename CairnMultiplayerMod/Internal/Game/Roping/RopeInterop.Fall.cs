using System;
using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Life;
using CairnMultiplayerMod.Internal.Game.Players;
using CairnMultiplayerMod.Internal.Networking;
using Il2Cpp;
using Il2CppTheGameBakers.Cairn.Netplay;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.Roping;

internal static partial class RopeInterop
{
    internal const string BraceMessageId = "rope.brace";
    private const string BraceText = "Bracing";
    private const float BraceRefreshSeconds = 0.35f;
    private const float StatusRepeatSeconds = 1f;
    private const float DrainStepCapSeconds = 0.25f;

    private static ushort _fallChannel;
    private static HudAdapter _fallHud;
    private static bool _bracing;
    private static bool _statusSent;

    /// <summary>The local climber is held still under a hanging neighbour. Movement hooks read this.</summary>
    internal static bool IsBracing => _bracing;
    private static PartnerPose _lastStatus;
    private static float _nextStatusAt;
    private static int _dropAfterFrame;
    private static int _refilledFrame = -1;
    private static readonly List<int> _fallNeighbours = new();

    /// <summary>The local climber is spending grip because a neighbour below hangs.</summary>
    internal static bool GripDraining { get; private set; }

    /// <summary>Cairn's critical-grip clock is running while that spend is on.</summary>
    internal static bool GripCritical { get; private set; }

    /// <summary>
    /// Seconds until Cairn drops this leader. Large when the critical-grip clock is not running.
    /// </summary>
    internal static float GripSecondsLeft { get; private set; } = float.PositiveInfinity;

    internal static void BindFallChannel(ushort channel) => _fallChannel = channel;

    internal static void BindFallHud(HudAdapter hud) => _fallHud = hud;

    internal static void AcceptFallState(int fromPlayerId, byte[] payload)
    {
        if (payload == null || payload.Length < 1) return;
        var value = payload[0];
        if (value > (byte)PartnerPose.Down) return;
        if (!RopeLinkState.IsLinked(RopeTeamRoles.LocalPlayerId, fromPlayerId)) return;
        PartnerFallSession.Remember(fromPlayerId, (PartnerPose)value);
    }

    /// <summary>
    /// Called while the tie with <paramref name="other"/> is still up, by the climber who
    /// cut it and by the one on the other end when the untie arrives. Each drops its own pawn.
    /// </summary>
    internal static void PrepareUntie(int other, bool localUntied)
    {
        var self = RopeTeamRoles.LocalPlayerId;
        if (!RopeLinkState.IsLinked(self, other)) return;

        var local = ReadLocal();
        var result = PartnerFallPenalty.Untie(
            IsAbove(self, other), localUntied, local.Hanging, PartnerFallSession.PoseOf(other) == PartnerPose.Hanging);
        if (result.RefillGrip) RefillGrip();
        if (result.DropLocal)
        {
            // The rope-hang module crashes in OnModuleStop once the untie has cleared
            // the rope. Leave it first, while that rope is still attached. A piton can
            // still catch this, and the later drop runs again after the chain is clear.
            if (PartnerFallPenalty.IsSuspendedOnRope(CurrentModuleName()))
                DropHanging();
            ArmDrop();
        }
    }

    /// <summary>
    /// Each tie is one leader and one follower: the upper climber and the lower one. The
    /// lower climber braces under a hanging neighbour; the upper one spends grip holding a
    /// hanging neighbour below.
    /// </summary>
    internal static void TickPartnerFall(NetworkManager network)
    {
        TryDrop();

        var self = RopeTeamRoles.LocalPlayerId;
        RopeLinkState.CopyNeighbours(self, _fallNeighbours);
        if (_fallNeighbours.Count == 0)
        {
            StopHoldingPartner();
            return;
        }

        var local = ReadLocal();
        Publish(network, local.Status);
        var brace = false;
        var drain = false;
        foreach (var neighbour in _fallNeighbours)
        {
            var localIsLeader = IsAbove(self, neighbour);
            var hold = PartnerFallPenalty.Tick(
                linked: true,
                leaderLeft: false,
                localIsLeader,
                local.Falling,
                local.OffBelay,
                local.Down,
                PartnerFallSession.PoseOf(neighbour),
                !localIsLeader && PartnerFallSession.BraceLatched);
            if (!localIsLeader) PartnerFallSession.BraceLatched = hold.Latched;
            brace |= hold.Brace;
            drain |= hold.Drain;
        }

        ApplyBrace(brace);
        GripDraining = drain;
        ClearCriticalGrip();
        if (!drain) return;
        DrainGrip(Time.unscaledDeltaTime);
        ReadCriticalGrip();
    }

    internal static void ResetPartnerFall()
    {
        _statusSent = false;
        _dropAfterFrame = 0;
        GripDraining = false;
        ClearCriticalGrip();
        PartnerFallSession.Reset();
        ApplyBrace(false);
    }

    /// <summary>This climber is dangling, falling, or off belay. A hold on the wall is not.</summary>
    internal static bool LocalClimberIsHanging() => ReadLocal().Hanging;

    /// <summary>
    /// Every neighbour is gone. Let go of the brace and the grip drain. A drop that was
    /// just armed still happens on a later frame, once the segment is down.
    /// </summary>
    internal static void StopHoldingPartner()
    {
        GripDraining = false;
        ClearCriticalGrip();
        if (!_statusSent && !_bracing) return;
        _statusSent = false;
        PartnerFallSession.ForgetNeighbours();
        ApplyBrace(false);
    }

    /// <summary>
    /// The tie has already ended. Finish a hang that was armed while the rope was still up,
    /// then give Climbot its belay back. The ordinary play tick does this only while the
    /// session is connected.
    /// </summary>
    internal static void FinishLeavingUntie()
    {
        if (PartnerFallSession.DropPending)
        {
            TryDrop();
            if (!RopeLinkState.IsTied(RopeTeamRoles.LocalPlayerId))
                StopHoldingPartner();
            return;
        }

        ReturnBelayToClimbot();
    }

    /// <summary>
    /// Where this climber stands, read on the spot: the pawn state other machines get is a
    /// tenth of a second old, and a drop has to count from its first frame.
    /// </summary>
    internal static ClimberFooting LocalFooting()
    {
        try
        {
            var mode = PawnManager.Instance?.CurrentMode;
            if (mode == PawnControllerSwitcher.Mode.Walking) return ClimberFooting.Ground;
            if (mode != PawnControllerSwitcher.Mode.Climbing) return ClimberFooting.Unsteady;
            var local = ReadLocal();
            return local.Hanging || local.Down ? ClimberFooting.Unsteady : ClimberFooting.Wall;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.local-footing", exception);
            return ClimberFooting.Unsteady;
        }
    }

    /// <summary>The upper climber of a tie, by harness height. Unknown heights count as not above.</summary>
    private static bool IsAbove(int self, int other)
        => TryGetClimberHeight(self, out var mine) && TryGetClimberHeight(other, out var theirs) && mine > theirs;

    private static void Publish(NetworkManager network, PartnerPose pose)
    {
        if (network == null || _fallChannel == 0) return;
        var now = Time.unscaledTime;
        if (_statusSent && pose == _lastStatus && now < _nextStatusAt) return;
        _statusSent = true;
        _lastStatus = pose;
        _nextStatusAt = now + StatusRepeatSeconds;
        network.SendFeatureStream(_fallChannel, new[] { (byte)pose }, reliable: true);
    }

    private static void ArmDrop()
    {
        // The leave path may already have armed this, before the link was removed.
        // Still record the frame, or the drop could run in the same breath as the untie.
        if (!PartnerFallSession.DropPending)
            PartnerFallSession.ArmDrop();
        _dropAfterFrame = Time.frameCount;
    }

    private static void TryDrop()
    {
        if (!PartnerFallSession.DropPending || Time.frameCount <= _dropAfterFrame) return;
        PartnerFallSession.CompleteDrop();
        DropHanging();
    }

    private static void DropHanging()
    {
        var pawn = ResolveLocalClimbController();
        if (pawn == null) return;
        try
        {
            var moduleName = ModuleName(pawn);
            if (PartnerFallPenalty.IsUnsecuredFallModule(moduleName) && pawn.IsFalling) return;
            if (PartnerFallPenalty.IsSuspendedOnRope(moduleName))
            {
                RopeTeamFallPatch.FallOffRope(pawn);
                ModLog.Info("[RopeTeam] The untie dropped a hanging climber.");
                return;
            }

            StartUnsecuredFall(pawn, FallReason.Voluntary);
            ModLog.Info("[RopeTeam] The untie dropped a hanging climber.");
        }
        catch (Exception exception)
        {
            ModLog.Warning("[RopeTeam] Cairn refused the untie fall from "
                + ModuleName(pawn) + ": " + exception);
        }
    }

    private static void DrainGrip(float deltaSeconds)
    {
        if (deltaSeconds <= 0f) return;
        var portion = Math.Min(deltaSeconds, DrainStepCapSeconds) / PartnerFallPenalty.FullGripSeconds;
        var pawn = ResolveLocalClimbController();
        var limbs = pawn?.limbs;
        if (limbs == null) return;
        var ignore = IgnoresStamina(pawn);
        try
        {
            for (var index = 0; index < limbs.Length; index++)
            {
                var limb = limbs[index];
                if (limb == null) continue;
                var before = limb.StaminaRatio;
                limb.ConsumeBaseStaminaRatio(portion, 0f);
                if (ignore) limb.SetStaminaRatio(Math.Max(0f, before - portion));
            }
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.fall-drain", exception);
        }
    }

    private static void RefillGrip()
    {
        if (_refilledFrame == Time.frameCount) return;
        _refilledFrame = Time.frameCount;
        var limbs = ResolveLocalClimbController()?.limbs;
        if (limbs == null) return;
        try
        {
            for (var index = 0; index < limbs.Length; index++)
            {
                var limb = limbs[index];
                if (limb == null) continue;
                limb.SetStaminaRatio(1f);
            }

            ModLog.Info("[RopeTeam] The climber above cut the rope and took a full grip back.");
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.fall-refill", exception);
        }
    }

    private static void ClearCriticalGrip()
    {
        GripCritical = false;
        GripSecondsLeft = float.PositiveInfinity;
    }

    /// <summary>
    /// Cairn's critical-grip clock counts up to the length of the window. The time left is
    /// that length minus the clock. A good hold runs the clock back, and this clears.
    /// The exhausted flag stays out of this. It turns on as the leader falls, after the
    /// drain has already stopped, so the tip would never get all of its conditions at once.
    /// </summary>
    private static void ReadCriticalGrip()
    {
        try
        {
            var pawn = ResolveLocalClimbController();
            if (pawn == null || !pawn.IsInCriticalStaminaState()) return;
            var length = pawn.CriticalStaminaStateDuration;
            var elapsed = pawn.criticalStaminaTimer;
            if (!float.IsFinite(length) || !float.IsFinite(elapsed)) return;
            GripCritical = true;
            GripSecondsLeft = length - elapsed;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.fall-critical", exception);
        }
    }

    private static bool IgnoresStamina(ClimbingV2PawnController pawn)
    {
        try
        {
            return pawn?.CurrentModule != null && pawn.CurrentModule.IgnoreStamina;
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.fall-ignore-stamina", exception);
            return false;
        }
    }

    private static void ApplyBrace(bool brace)
    {
        if (brace)
        {
            if (!_bracing) ModLog.Info("[RopeTeam] Bracing.");
            _fallHud?.ShowMessage(BraceMessageId, BraceText, BraceRefreshSeconds);
            _bracing = true;
            return;
        }

        if (!_bracing) return;
        ModLog.Info("[RopeTeam] The brace let go.");
        _fallHud?.HideMessage(BraceMessageId);
        _bracing = false;
    }

    /// <summary>
    /// Cairn's hang after a piton catch. CurrentModule is boxed as the base module,
    /// so the hang-idle cast is what exposes the in-air mode.
    /// </summary>
    private static bool IsVoidHang(ClimbingV2PawnControllerModule module)
    {
        var hang = module?.TryCast<ClimbingV2PawnControllerModuleHangIdle>();
        return hang != null && hang.hangIdleMode == HangIdleMode.Void;
    }

    private readonly struct LocalPose
    {
        internal LocalPose(PartnerPose status, bool falling, bool offBelay, bool down)
        {
            Status = status;
            Falling = falling;
            OffBelay = offBelay;
            Down = down;
        }

        internal PartnerPose Status { get; }
        internal bool Falling { get; }
        internal bool OffBelay { get; }
        internal bool Hanging => Status == PartnerPose.Hanging;
        internal bool Down { get; }
    }

    private static LocalPose ReadLocal()
    {
        var dead = PawnCaptureInterop.GetLocalPawnState() == NetFrame.PawnStateType.Dead
                   || LifeInterop.IsLocalPlayerDead();
        var pawn = ResolveLocalClimbController();
        if (pawn == null)
        {
            var state = PawnCaptureInterop.GetLocalPawnState();
            var falling = state == NetFrame.PawnStateType.Falling;
            var status = PartnerFallPenalty.Classify(dead, falling, offBelay: false, moduleName: null);
            if (state == NetFrame.PawnStateType.Climbing && status == PartnerPose.OnGround)
                status = PartnerPose.Climbing;
            return new LocalPose(status, falling, false, dead || status == PartnerPose.Down);
        }

        try
        {
            var moduleName = ModuleName(pawn);
            var module = ClimbModulePolicy.Classify(moduleName);
            var offBelay = pawn.IsOffBelay
                           || (module == ClimbModuleKind.Other
                               && moduleName.Contains("OffBelay", StringComparison.Ordinal));
            var falling = pawn.IsFalling || pawn.IsSecureFalling
                          || module is ClimbModuleKind.Falling or ClimbModuleKind.SecuredFalling
                          || PartnerFallPenalty.IsSuspendedOnRope(moduleName);
            var status = PartnerFallPenalty.Classify(
                dead, falling, offBelay, moduleName, IsVoidHang(pawn.CurrentModule));
            return new LocalPose(status, falling, offBelay, dead || status == PartnerPose.Down);
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("rope.fall-pose", exception);
            return new LocalPose(PartnerPose.OnGround, false, false, dead);
        }
    }

    /// <summary>
    /// Cairn's unsecured fall. The position is an Il2Cpp nullable object: a plain
    /// default is null, and the call refuses it before the fall starts.
    /// </summary>
    internal static void StartUnsecuredFall(ClimbingV2PawnController pawn, FallReason reason)
    {
        var position = pawn.transform != null ? pawn.transform.position : Vector3.zero;
        pawn.ToFallingModuleUnsecure(reason, new Il2CppSystem.Nullable<Vector3>(position), null);
    }

    private static string CurrentModuleName()
    {
        var pawn = ResolveLocalClimbController();
        return pawn == null ? "" : ModuleName(pawn);
    }

    private static string ModuleName(ClimbingV2PawnController pawn)
    {
        var module = pawn.CurrentModule;
        if (module == null) return "";
        return module.GetIl2CppType()?.Name ?? module.type.ToString() ?? "";
    }
}
