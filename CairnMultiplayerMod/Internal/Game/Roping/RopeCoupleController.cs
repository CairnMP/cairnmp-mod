using System.Collections.Generic;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Life;
using CairnMultiplayerMod.Internal.Game.Players;
using CairnMultiplayerMod.Internal.Networking;
using CairnMultiplayerMod.Internal.Networking.Authoritative;
using Il2CppTheGameBakers.Cairn.Netplay;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// The local climber's ties: the key that ties and unties, the safety teardowns, the roles
/// read from the climbers' heights, and the segments kept in step with the tie.
/// </summary>
internal sealed class RopeCoupleController
{
    /// <summary>How long a fresh death counts as undecided: the game rules on the death screen
    /// a moment after the body goes limp, and the rope must not be cut before it has.</summary>
    private const float DeathDecisionGraceSeconds = 2f;

    /// <summary>How often the roles, the marks and the rope's reach are read again.</summary>
    private const float RoleRefreshSeconds = 0.2f;

    /// <summary>
    /// Room past the rope's length before a tie is called broken. A caught fall stretches
    /// the rope a little; a teleport or a story scene moves a climber much further.
    /// </summary>
    private const float OverLengthSlackMeters = 5f;

    internal const string ToggleKeyName = "L";
    private static readonly Key ToggleKey = System.Enum.Parse<Key>(ToggleKeyName);

    private readonly NetworkManager _network;
    private readonly RuntimeState _state;
    private readonly System.Func<int, bool> _isHanging;

    // Hard teardown is broadcast once per episode to avoid reliable-packet spam.
    private bool _ropeHardTornDown;
    private bool _unclippedForDeath;
    private float _deadSince = -1f;
    private float _nextRoleRefreshAt;
    private int _headId;
    private int _tailId;
    private readonly List<PracticePartner.LinkCandidate> _linkCandidates = new();
    private readonly List<int> _neighbours = new();
    private readonly List<int> _climbers = new();
    private readonly HashSet<int> _fallingNeighbours = new();
    private readonly HashSet<int> _neighboursOnWall = new();

    internal RopeCoupleController(NetworkManager network, RuntimeState state)
    {
        _network = network;
        _state = state ?? throw new System.ArgumentNullException(nameof(state));
        _isHanging = IsHanging;
    }

    internal void Tick()
    {
        if (_network == null)
        {
            RopeClipPrompt.Hide();
            RopeRoleMarks.Hide();
            return;
        }

        RopeTeamRoles.SetLocalPlayer(_network.LocalPlayerId);

        // Teardown must remain reachable outside InGame.
        if (!TickRopeSafety() || _state.LocalPlayerState != PlayerState.InGame)
        {
            // A disconnect ends the tie and then leaves the world running. The hang
            // still has to finish once the segment is down.
            if (_state.LocalPlayerState == PlayerState.InGame && !RopeLinkState.IsTied(SelfId()))
                RopeInterop.FinishLeavingUntie();
            RopeClipPrompt.Hide();
            RopeRoleMarks.Hide();
            return;
        }

        var self = _network.LocalPlayerId;
        if (!InputCaptureState.IsKeyboardCaptured)
            HandleRopeClipInput();
        RopeInterop.TickSharedRope(self, _isHanging);
        if (Time.unscaledTime >= _nextRoleRefreshAt)
        {
            _nextRoleRefreshAt = Time.unscaledTime + RoleRefreshSeconds;
            UntieOverLength(self);
            RefreshRoles(self);
        }

        TickUnanchoredFall(self);
        RopeInterop.TickPartnerFall(_network);
        TickRopePrompt();
        RopeRoleMarks.Present(self, _headId, _tailId, RemotePlayerManager.ShowNames);
    }

    /// <summary>
    /// Hard exits break the logical link; transient loading and bivouacs release only native
    /// anchors so the link can survive scene streaming.
    /// </summary>
    private bool TickRopeSafety()
    {
        bool connected = _network.IsConnected && _network.IsHandshakeComplete;
        bool inGame = _state.LocalPlayerState == PlayerState.InGame;
        bool dead = PawnCaptureInterop.GetLocalPawnState() == NetFrame.PawnStateType.Dead;
        bool gameOver = GameLifecycleService.TryGetGameLifecycle(out var lifecycle, out _)
                        && lifecycle == CairnGameLifecycleState.GameOver;
        bool atMainMenu = SceneRoles.IsMainMenuArea(_state.CurrentScene);

        if (!dead)
        {
            _deadSince = -1f;
            _unclippedForDeath = false;
            // A climber back on their feet can die again. Leave the flag set through a
            // disconnect or the menu, or the teardown would repeat every frame.
            if (connected && !gameOver && !atMainMenu)
                _ropeHardTornDown = false;
        }
        else if (_deadSince < 0f)
        {
            _deadSince = Time.unscaledTime;
        }

        // The grace is the moment before the death screen has been held or opened. A held
        // death unclips once, as if this climber pressed the rope control. A death that
        // plays out still takes the hard teardown.
        var withinGrace = dead && Time.unscaledTime - _deadSince < DeathDecisionGraceSeconds;
        var action = RopeSafety.Decide(
            connected,
            inGame,
            dead,
            DeathScreenPatch.IsHoldingDeath,
            withinGrace,
            gameOver,
            atMainMenu,
            _unclippedForDeath,
            _ropeHardTornDown);

        switch (action)
        {
            case RopeSafetyAction.TearDown:
                // Untie first. Releasing the rope before that leaves a hang with nothing to leave.
                _ropeHardTornDown = true;
                TearDownAllLocalRopeLinks(!connected ? "disconnected"
                    : dead ? "local player died"
                    : gameOver ? "game over"
                    : "returned to main menu",
                    notify: connected);
                return false;

            case RopeSafetyAction.UnclipOnce:
                _unclippedForDeath = true;
                _ropeHardTornDown = false;
                UnclipHeldDeath();
                return false;

            case RopeSafetyAction.ReleaseAnchors:
                // Leave _ropeHardTornDown as it is. Clearing it here made the next hard
                // frame tear the rope down again.
                if (RopeInterop.HasSegments)
                    RopeInterop.DetachAllSegments();
                return false;

            default:
                _ropeHardTornDown = false;
                return true;
        }
    }

    /// <summary>One voluntary unclip from every neighbour.</summary>
    private void UnclipHeldDeath()
    {
        int self = _network.LocalPlayerId;
        RopeLinkState.CopyNeighbours(self, _neighbours);
        if (_neighbours.Count == 0) return;
        foreach (var neighbour in _neighbours)
            ReleaseClip(self, neighbour);
        ModLog.Info($"[RopeCouple] Unclipped {_neighbours.Count} link(s): a climber died");
    }

    /// <summary>
    /// A climber left. Untie before their ghost is destroyed, so a hang on that rope is
    /// dropped while the rope is still there. Someone not tied to this climber is ignored.
    /// </summary>
    internal void PartnerLeft(int playerId)
    {
        var self = SelfId();
        var untied = RopeDisconnect.Untie(
            self,
            playerId,
            RopeInterop.LocalClimberIsHanging(),
            () => RopeInterop.PrepareUntie(playerId, localUntied: false));
        PartnerFallSession.Forget(playerId);
        if (!untied) return;
        if (!RopeLinkState.IsTied(self)) RopeInterop.StopHoldingPartner();
        ModLog.Info($"[RopeCouple] Untied from player {playerId}: they left");
    }

    private void TearDownAllLocalRopeLinks(string reason, bool notify)
    {
        var self = SelfId();
        RopeLinkState.CopyNeighbours(self, _neighbours);
        var count = _neighbours.Count;
        var canNotify = notify && _network.IsConnected && _network.IsHandshakeComplete;
        RopeDisconnect.EndSession(
            self,
            _neighbours,
            RopeInterop.LocalClimberIsHanging(),
            neighbour =>
            {
                // This climber did not press the cut, so a hang is dropped and the grip is not refilled.
                RopeInterop.PrepareUntie(neighbour, localUntied: false);
                if (canNotify) _network.SendRopeClip(neighbour, false);
            },
            RopeInterop.DetachAllSegments);
        RopeInterop.StopHoldingPartner();
        if (count == 0) return;
        ModLog.Info($"[RopeCouple] Auto-unclipped {count} link(s): {reason}");
    }

    /// <summary>Who this client is. After the socket resets, the tie still remembers.</summary>
    private int SelfId()
    {
        var self = _network.LocalPlayerId;
        return self > 0 ? self : RopeTeamRoles.LocalPlayerId;
    }

    /// <summary>
    /// A mod's own activity can stop the climber tying in. Untying, the cut prompt and the
    /// rope's safety stay, so a climber tied before it began, or by a teammate, can get free.
    /// </summary>
    private static bool ModsAllowTying => CairnMultiplayer.Api.MultiplayerApi.Runtime.Context.RopeLinking;

    private void HandleRopeClipInput()
    {
        var keyboard = Keyboard.current;
        var keyboardPressed = keyboard != null && keyboard[ToggleKey].wasPressedThisFrame;
        if (!keyboardPressed && !RightStickLinkPressed()
            && !ModControllerInput.WasPressed(ControllerShortcut.ToggleRope))
            return;

        // A tied climber unties from every neighbour, including at zero slack.
        int self = _network.LocalPlayerId;
        RopeLinkState.CopyNeighbours(self, _neighbours);
        if (_neighbours.Count > 0)
        {
            foreach (var neighbour in _neighbours)
            {
                ReleaseClip(self, neighbour);
                ModLog.Info($"[RopeCouple] Unclip from player {neighbour}");
            }

            return;
        }

        if (!ModsAllowTying) return;
        if (!_network.TryGetLinkPosition(_network.LocalPlayerId, out var originX, out var originY, out var originZ))
        {
            ModLog.Info("[RopeCouple] Link pressed — this climber has no stored in-game pose yet.");
            return;
        }

        var localPos = new Vector3(originX, originY, originZ);
        FillLinkCandidates(localPos);
        int bestId = PracticePartner.ChooseLinkTarget(_linkCandidates, RopeRequests.LinkRangeMeters);
        float bestDist = float.MaxValue;
        for (var i = 0; i < _linkCandidates.Count; i++)
        {
            if (_linkCandidates[i].Id != bestId) continue;
            bestDist = _linkCandidates[i].Distance;
            break;
        }

        if (bestId < 0)
        {
            int total = _network.RemotePlayers.Count;
            var sb = new System.Text.StringBuilder();
            foreach (var kv in _network.RemotePlayers)
            {
                var rp = kv.Value;
                if (rp == null) { sb.Append($" [{kv.Key}:null]"); continue; }
                if (!_network.TryGetLinkPosition(kv.Key, out var x, out var y, out var z))
                {
                    sb.Append($" [{kv.Key} state={rp.State} stored=no]");
                    continue;
                }
                float d = Vector3.Distance(localPos, new Vector3(x, y, z));
                sb.Append($" [{kv.Key} state={rp.State} dist={d:F1}m stored]");
            }
            ModLog.Info($"[RopeCouple] Link pressed — no eligible ghost within {RopeRequests.LinkRangeMeters:F0}m " +
                $"(remote players: {total}):{(total == 0 ? " none" : sb.ToString())}");
            return;
        }

        _network.SendRopeClip(bestId, true);
        ModLog.Info($"[RopeCouple] Clip to player {bestId} at {bestDist:F1}m");
    }

    /// <summary>
    /// One row for both presses. Clip-in uses the same reach test as the key. Cut rope
    /// waits until about a second is left on the critical-grip clock.
    /// </summary>
    private void TickRopePrompt()
    {
        var inputAvailable = !InputCaptureState.IsKeyboardCaptured;
        if (RopeCutPromptPolicy.ShouldShow(
                RopeInterop.GripDraining,
                RopeInterop.GripCritical,
                RopeInterop.GripSecondsLeft,
                inputAvailable))
        {
            RopeClipPrompt.Tick(true, RopeClipPrompt.CutLabel);
            return;
        }

        var linked = RopeLinkState.IsTied(_network.LocalPlayerId);
        RopeClipPrompt.Tick(
            RopeClipPromptPolicy.ShouldShow(linked, !linked && ModsAllowTying && HasClipTargetInRange(), inputAvailable),
            RopeClipPrompt.Label);
    }

    private bool HasClipTargetInRange()
    {
        if (!_network.TryGetLinkPosition(_network.LocalPlayerId, out var x, out var y, out var z))
            return false;
        FillLinkCandidates(new Vector3(x, y, z));
        return PracticePartner.ChooseLinkTarget(_linkCandidates, RopeRequests.LinkRangeMeters) >= 0;
    }

    private void FillLinkCandidates(Vector3 localPos)
    {
        _linkCandidates.Clear();
        foreach (var kv in _network.RemotePlayers)
        {
            if (!_network.TryGetLinkPosition(kv.Key, out var x, out var y, out var z)) continue;
            var d = Vector3.Distance(localPos, new Vector3(x, y, z));
            _linkCandidates.Add(new PracticePartner.LinkCandidate(kv.Key, d, PracticePartner.Is(kv.Key)));
        }
    }

    /// <summary>
    /// A bare right-stick click ties or unties. The same click with View/Share held is the
    /// emergency input release, so that chord leaves the rope alone.
    /// </summary>
    private static bool RightStickLinkPressed()
    {
        var pad = Gamepad.current;
        return pad != null && !pad.selectButton.isPressed && pad.rightStickButton.wasPressedThisFrame;
    }

    private void ReleaseClip(int self, int other)
    {
        RopeInterop.PrepareUntie(other, localUntied: true);
        _network.SendRopeClip(other, false);
        RopeLinkState.Apply(self, other, false);
    }

    /// <summary>
    /// A neighbour further away than the rope reaches has been moved by the game: a
    /// teleport, a story scene, a respawn. The tie ends, and the climbers tie again.
    /// </summary>
    private void UntieOverLength(int self)
    {
        RopeLinkState.CopyNeighbours(self, _neighbours);
        if (_neighbours.Count == 0) return;
        if (!RopeInterop.TryGetClimberPosition(self, out var here)) return;
        var reach = RopeInterop.TeamRopeMeters + OverLengthSlackMeters;
        foreach (var neighbour in _neighbours)
        {
            if (!RopeInterop.TryGetClimberPosition(neighbour, out var there)) continue;
            var distance = Vector3.Distance(here, there);
            if (distance <= reach) continue;
            ReleaseClip(self, neighbour);
            ModLog.Info($"[RopeCouple] Untied from player {neighbour}: {distance:F0} m apart, past the rope's {reach:F0} m");
        }
    }

    /// <summary>
    /// The local role, and the head and tail marks of this climber's rope: the highest
    /// climber places, the lowest takes up, as in Cairn.
    /// </summary>
    private void RefreshRoles(int self)
    {
        var links = RopeLinkState.Links;
        var tied = RopeLinkState.IsTied(self);
        var middle = RopeChainRules.IsMiddle(self, links);
        var height = float.NaN;
        var neighbourHeight = float.NaN;
        if (tied && !middle
            && RopeInterop.TryGetClimberHeight(self, out var mine)
            && RopeInterop.TryGetClimberHeight(RopeChainRules.EndNeighbourOf(self, links), out var theirs))
        {
            height = mine;
            neighbourHeight = theirs;
        }

        RopeTeamRoles.SetRole(RopeChainRules.RoleOf(tied, middle, height, neighbourHeight, RopeTeamRoles.LocalRole));
        FindRopeEnds(self);
    }

    private void FindRopeEnds(int self)
    {
        _headId = 0;
        _tailId = 0;
        RopeChainRules.CopyClimbersOnRope(self, RopeLinkState.Links, _climbers);
        if (_climbers.Count < 2) return;
        var highest = float.NegativeInfinity;
        var lowest = float.PositiveInfinity;
        foreach (var climber in _climbers)
        {
            if (!RopeInterop.TryGetClimberHeight(climber, out var height)) continue;
            if (height > highest) { highest = height; _headId = climber; }
            if (height < lowest) { lowest = height; _tailId = climber; }
        }
    }

    /// <summary>A climber whose weight the rope is holding: its length stays where it is.</summary>
    private bool IsHanging(int playerId)
    {
        if (playerId == _network.LocalPlayerId) return RopeInterop.LocalClimberIsHanging();
        if (PartnerFallSession.PoseOf(playerId) == PartnerPose.Hanging) return true;
        return _network.RemotePlayers.TryGetValue(playerId, out var remote) && remote != null && remote.HasPlayerFrame
            && PawnCaptureInterop.GetPawnStateFromFrame(remote.PlayerFrame) == NetFrame.PawnStateType.Falling;
    }

    /// <summary>
    /// A neighbour who starts an unsecured fall takes this climber too when the segment
    /// between them holds no piton: off the wall, or off their feet on the ground.
    /// </summary>
    private void TickUnanchoredFall(int self)
    {
        RopeLinkState.CopyNeighbours(self, _neighbours);
        if (_neighbours.Count == 0)
        {
            _fallingNeighbours.Clear();
            _neighboursOnWall.Clear();
            return;
        }

        foreach (var neighbour in _neighbours)
        {
            var state = _network.RemotePlayers.TryGetValue(neighbour, out var remote) && remote != null
                        && remote.HasPlayerFrame
                ? PawnCaptureInterop.GetPawnStateFromFrame(remote.PlayerFrame)
                : NetFrame.PawnStateType.Invalid;
            if (state != NetFrame.PawnStateType.Falling)
            {
                _fallingNeighbours.Remove(neighbour);
                if (state == NetFrame.PawnStateType.Climbing) _neighboursOnWall.Add(neighbour);
                else if (state != NetFrame.PawnStateType.Invalid) _neighboursOnWall.Remove(neighbour);
                continue;
            }

            if (!_fallingNeighbours.Add(neighbour)) continue;
            var owner = RopeLinkState.NextOf(self) == neighbour ? self : neighbour;
            var reaction = UnanchoredFallPolicy.React(
                RopeInterop.SegmentHasPitons(owner), RopeInterop.LocalFooting(), _neighboursOnWall.Contains(neighbour));
            if (reaction == UnanchoredFall.OffTheWall) RopeInterop.FallUnsecuredWithPartner();
            else if (reaction == UnanchoredFall.OffTheirFeet) RopeInterop.PullOffFeet();
        }
    }

    internal void ClearLinks()
    {
        RopeClipPrompt.Hide();
        RopeRoleMarks.Hide();
        // The socket may already be down. Still drop a hang before the rope is released.
        TearDownAllLocalRopeLinks("session ended", notify: false);
        RopeInterop.DetachAllSegments();
        RopeLinkState.Clear();
        RopeTeamRoles.Disarm();
        RopeInterop.StopHoldingPartner();
        _ropeHardTornDown = false;
        _fallingNeighbours.Clear();
        _neighboursOnWall.Clear();
        _headId = 0;
        _tailId = 0;
    }

    /// <summary>Logical links intentionally survive scene streaming and clear only on disconnect.</summary>
    internal void Reset()
    {
        RopeClipPrompt.Hide();
    }
}
