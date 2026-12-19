using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CairnMultiplayer.Api;
using CairnMultiplayer.Shared;
using CairnMultiplayer.Shared.Extensions;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Extensions;
using CairnMultiplayerMod.Internal.Networking.Authoritative;

namespace CairnMultiplayerMod.Internal.Networking;

internal sealed partial class NetworkManager
{
    private readonly Dictionary<int, HashSet<string>> _enabledExtensionsByPlayer = new();
    // Admission belongs to actual Steam presence, not a client-controlled disconnect packet.
    private readonly HashSet<ulong> _manifestHandledPeers = new();
    private ExtensionNetworkBridge _extensionBridge;
    private ExtensionOutbox _extensionOutbox;

    private ExtensionOutbox ExtensionTraffic => _extensionOutbox ??= new ExtensionOutbox(SteamSink);

    private void InitializeExtensionApi()
    {
        _enabledExtensionsByPlayer.Clear();
        _extensionBridge = new ExtensionNetworkBridge(this);
        MultiplayerApi.Runtime.Attach(_extensionBridge);

        if (_steamLobby?.IsHost == true)
        {
            _enabledExtensionsByPlayer[LocalPlayerId] = MultiplayerApi.Runtime.Manifest()
                .Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
            MultiplayerApi.Runtime.NotifySessionReady();
            return;
        }

        SendSteamPacketToHost(PacketId.ClientExtensionManifest, new ClientExtensionManifest
        {
            Entries = MultiplayerApi.Runtime.Manifest(),
        }, reliable: true);
    }

    private bool HandleExtensionHostPacket(ulong remoteSteamId, PacketId id, System.IO.BinaryReader reader)
    {
        int playerId = EnsureSteamRemotePlayer(remoteSteamId);
        if (id == PacketId.ClientExtensionManifest)
        {
            HandleClientExtensionManifest(remoteSteamId, playerId, reader);
            return true;
        }

        if (!_enabledExtensionsByPlayer.ContainsKey(playerId))
            return true; // Admission is incomplete: ignore every gameplay/API packet.

        if (id == PacketId.ClientExtensionCommand)
        {
            HandleClientExtensionCommand(playerId, reader);
            return true;
        }

        if (id == PacketId.ClientExtensionStream)
        {
            HandleClientExtensionStream(playerId, reader);
            return true;
        }

        return false;
    }

    private void HandleClientExtensionManifest(
        ulong remoteSteamId,
        int playerId,
        System.IO.BinaryReader reader)
    {
        if (!_manifestHandledPeers.Add(remoteSteamId)) return;
        var manifest = new ClientExtensionManifest();
        manifest.Deserialize(reader);
        var result = ExtensionNegotiator.Negotiate(MultiplayerApi.Runtime.Manifest(), manifest.Entries);
        var enabled = result.EnabledExtensionIds.ToArray();
        SendSteamPayload(new Il2CppSteamworks.CSteamID(remoteSteamId),
            BuildPayload(PacketId.ServerExtensionManifestResult, new ServerExtensionManifestResult
            {
                Accepted = result.Accepted,
                Reason = result.Reason,
                EnabledExtensionIds = enabled,
            }), reliable: true);

        if (!result.Accepted)
        {
            _enabledExtensionsByPlayer.Remove(playerId);
            ModLog.Warning($"[Extensions] Rejected player {playerId}: {result.Reason}");
            return;
        }

        bool wasAdmitted = _enabledExtensionsByPlayer.ContainsKey(playerId);
        _enabledExtensionsByPlayer[playerId] = enabled.ToHashSet(StringComparer.Ordinal);
        SendPeerStatusesTo(playerId);
        if (!wasAdmitted)
            BroadcastPeerStatus(playerId, joined: true);
        SendSteamSnapshotTo(remoteSteamId);
        SendExtensionSnapshotTo(playerId);
        if (!wasAdmitted)
            MultiplayerApi.Runtime.NotifyPlayerJoined(ToApiPlayer(playerId));
        ModLog.Info($"[Extensions] Player {playerId} admitted with {enabled.Length} extension(s).");
    }

    private void HandleClientExtensionCommand(int playerId, System.IO.BinaryReader reader)
    {
        var command = new ClientExtensionCommand();
        command.Deserialize(reader);
        var result = MultiplayerApi.Runtime.ExecuteHostCommand(playerId, command);
        // Never queued behind the extension's paced traffic: a sender waiting on a large state
        // would time out, and might retry a command that did commit.
        SteamSink.SendTo(playerId, PacketId.ServerExtensionCommandResult, new ServerExtensionCommandResult
        {
            RequestId = result.RequestId,
            Status = (ExtensionCommandStatus)result.Status,
            Reason = result.Reason,
        }, NetReliability.ReliableOrdered);
    }

    private void HandleClientExtensionStream(int playerId, System.IO.BinaryReader reader)
    {
        var packet = new ClientExtensionStream();
        packet.Deserialize(reader);
        if (!MultiplayerApi.Runtime.AcceptClientStream(playerId, packet)) return;
        _extensionBridge.RelayStream(new ServerExtensionStream
        {
            FromPlayerId = playerId,
            ExtensionId = packet.ExtensionId,
            StreamId = packet.StreamId,
            Payload = packet.Payload,
        }, exceptPlayerId: playerId);
    }

    // The extensions that ship with CairnMP are small and keep their own pace.
    private static bool IsPaced(string extensionId) => !MultiplayerApi.Runtime.IsPrivileged(extensionId);

    private bool IsExtensionPeerAdmitted(ulong remoteSteamId)
        => _enabledExtensionsByPlayer.ContainsKey(StableSteamPlayerId(remoteSteamId));

    private void HandleExtensionManifestResult(System.IO.BinaryReader reader)
    {
        if (IsHandshakeComplete) return;
        var result = new ServerExtensionManifestResult();
        result.Deserialize(reader);
        if (!result.Accepted)
        {
            IsHandshakeComplete = false;
            LastError = result.Reason;
            OnHandshakeRejected?.Invoke(result.Reason);
            ModLog.Warning($"[Extensions] Host rejected this client: {result.Reason}");
            _steamLobby?.Leave();
            return;
        }

        var enabled = (result.EnabledExtensionIds ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        _enabledExtensionsByPlayer[LocalPlayerId] = enabled;
        _enabledExtensionsByPlayer[StableSteamPlayerId(_steamHostId)] = new HashSet<string>(enabled, StringComparer.Ordinal);
        IsHandshakeComplete = true;
        MultiplayerApi.Runtime.NotifySessionReady();
        OnHandshakeAck?.Invoke();
    }

    private void HandleExtensionCommandResult(System.IO.BinaryReader reader)
    {
        var result = new ServerExtensionCommandResult();
        result.Deserialize(reader);
        MultiplayerApi.Runtime.CompleteCommand(result);
    }

    private void HandleExtensionEvent(System.IO.BinaryReader reader)
    {
        var packet = new ServerExtensionEvent();
        packet.Deserialize(reader);
        MultiplayerApi.Runtime.ApplyEvent(packet);
    }

    private void HandleExtensionState(System.IO.BinaryReader reader)
    {
        var packet = new ServerExtensionState();
        packet.Deserialize(reader);
        MultiplayerApi.Runtime.ApplyState(packet);
    }

    private void HandleExtensionStateChunk(System.IO.BinaryReader reader)
    {
        var packet = new ServerExtensionStateChunk();
        packet.Deserialize(reader);
        MultiplayerApi.Runtime.ApplyStateChunk(packet);
    }

    private void HandleExtensionStream(System.IO.BinaryReader reader)
    {
        var packet = new ServerExtensionStream();
        packet.Deserialize(reader);
        MultiplayerApi.Runtime.ApplyStream(packet);
    }

    private void HandleExtensionPeerStatus(System.IO.BinaryReader reader)
    {
        var status = new ServerExtensionPeerStatus();
        status.Deserialize(reader);
        if (!status.Joined)
        {
            var player = ToApiPlayer(status.PlayerId);
            _enabledExtensionsByPlayer.Remove(status.PlayerId);
            MultiplayerApi.Runtime.NotifyPlayerLeft(player);
            return;
        }

        _enabledExtensionsByPlayer[status.PlayerId] =
            (status.EnabledExtensionIds ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
        if (status.PlayerId != LocalPlayerId)
            MultiplayerApi.Runtime.NotifyPlayerJoined(ToApiPlayer(status.PlayerId));
    }

    private void SendPeerStatusesTo(int targetPlayerId)
    {
        foreach (var pair in _enabledExtensionsByPlayer)
        {
            if (pair.Key == targetPlayerId) continue;
            SteamSink.SendTo(targetPlayerId, PacketId.ServerExtensionPeerStatus,
                new ServerExtensionPeerStatus
                {
                    PlayerId = pair.Key,
                    Joined = true,
                    EnabledExtensionIds = pair.Value.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                }, NetReliability.ReliableOrdered);
        }
    }

    private void BroadcastPeerStatus(int playerId, bool joined)
    {
        var enabled = _enabledExtensionsByPlayer.TryGetValue(playerId, out var set)
            ? set.OrderBy(x => x, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();
        var packet = new ServerExtensionPeerStatus
        {
            PlayerId = playerId,
            Joined = joined,
            EnabledExtensionIds = enabled,
        };
        foreach (var target in _enabledExtensionsByPlayer.Keys.ToArray())
        {
            if (target == LocalPlayerId || target == playerId) continue;
            SteamSink.SendTo(target, PacketId.ServerExtensionPeerStatus, packet, NetReliability.ReliableOrdered);
        }
    }

    private void SendExtensionSnapshotTo(int playerId)
    {
        if (!_enabledExtensionsByPlayer.TryGetValue(playerId, out var enabled)) return;
        foreach (var extensionId in enabled)
            foreach (var state in MultiplayerApi.Runtime.SnapshotFor(extensionId))
                ExtensionTraffic.Send(playerId, state, IsPaced(extensionId));
    }

    private void NotifyExtensionPeerLeft(int playerId)
    {
        if (!_enabledExtensionsByPlayer.ContainsKey(playerId)) return;
        var player = ToApiPlayer(playerId);
        // Peer status is the host's to announce. A client noticing the leave itself used to
        // send this Server* packet to everyone, who dropped it as non-host traffic.
        if (_steamLobby != null && _steamLobby.IsHost)
            BroadcastPeerStatus(playerId, joined: false);
        _extensionOutbox?.RemoveClient(playerId);
        _enabledExtensionsByPlayer.Remove(playerId);
        MultiplayerApi.Runtime.NotifyPlayerLeft(player);
    }

    private void ResetExtensionApi()
    {
        _manifestHandledPeers.Clear();
        _enabledExtensionsByPlayer.Clear();
        _extensionOutbox?.Clear();
        _extensionBridge = null;
        MultiplayerApi.Runtime.Detach();
    }

    private MultiplayerPlayer ToApiPlayer(int playerId)
    {
        bool isLocal = playerId == LocalPlayerId;
        bool isHost = playerId == StableSteamPlayerId(_steamHostId);
        string name;
        if (isLocal)
            name = _steamLobby?.LocalPersonaName ?? "Player";
        else if (_remotePlayers.TryGetValue(playerId, out var remote))
            name = remote.Name ?? $"Player{playerId}";
        else
            name = $"Player{playerId}";
        return new MultiplayerPlayer(playerId, name, isLocal, isHost);
    }

    private sealed class ExtensionNetworkBridge : IExtensionNetworkBridge
    {
        private readonly NetworkManager _network;
        internal ExtensionNetworkBridge(NetworkManager network) => _network = network;

        public bool IsConnected => _network._steamTransportActive;
        public bool IsSessionReady => IsConnected && IsAdmitted(_network.LocalPlayerId);
        public bool IsHost => _network._steamLobby?.IsHost == true;
        public int LocalPlayerId => _network.LocalPlayerId;
        public MultiplayerPlayer LocalPlayer => _network.ToApiPlayer(_network.LocalPlayerId);
        public IReadOnlyList<MultiplayerPlayer> Players
        {
            get
            {
                var players = new List<MultiplayerPlayer> { LocalPlayer };
                players.AddRange(_network._remotePlayers.Keys
                    .Where(_network._enabledExtensionsByPlayer.ContainsKey)
                    .Select(_network.ToApiPlayer));
                return players;
            }
        }

        public bool TryGetPlayer(int playerId, out MultiplayerPlayer player)
        {
            player = default;
            if (!IsKnownPlayer(playerId)) return false;
            player = _network.ToApiPlayer(playerId);
            return true;
        }

        public bool TryGetPresence(int playerId, out PlayerPresence presence)
        {
            presence = default;
            if (!IsKnownPlayer(playerId)) return false;
            if (playerId == _network.LocalPlayerId)
            {
                presence = new PlayerPresence(playerId, ToActivity(_network._localState), _network._localSceneName);
                return true;
            }

            var remote = _network._remotePlayers[playerId];
            presence = new PlayerPresence(playerId, ToActivity(remote.State), remote.SceneName);
            return true;
        }

        public bool TryGetSentPose(int playerId, out Vector3 position, out float yawDegrees)
        {
            position = default;
            yawDegrees = 0f;
            if (playerId == _network.LocalPlayerId || !IsKnownPlayer(playerId)) return false;
            var remote = _network._remotePlayers[playerId];
            if (!remote.HasPlayerFrame) return false;
            var root = remote.PlayerFrame.Positions;
            position = new Vector3(root[0], root[1], root[2]);
            yawDegrees = remote.YawDeg;
            return true;
        }

        public bool TryGetLobby(out LobbyInfo lobby)
        {
            lobby = default;
            var steamLobby = _network._steamLobby;
            if (!IsConnected || steamLobby?.IsInLobby != true) return false;
            var rules = steamLobby.CurrentModeRules;
            lobby = new LobbyInfo(steamLobby.CurrentRoomCode, ToLobbyMode(rules.Mode), rules.Name,
                ToLobbyWorld(steamLobby.CurrentWorld), steamLobby.MaxMembers, steamLobby.IsPublicLobby);
            return true;
        }

        public bool SendTeleport(int playerId, Vector3 position, float yawDegrees)
            => _network.SendTeleportToPlayer(playerId, position.X, position.Y, position.Z, yawDegrees);

        public bool IsExtensionEnabled(string extensionId, int playerId)
            => _network._enabledExtensionsByPlayer.TryGetValue(playerId, out var enabled) &&
               enabled.Contains(extensionId);

        public bool IsBacklogged(string extensionId) => _network._extensionOutbox?.IsBacklogged(extensionId) == true;

        private bool IsAdmitted(int playerId) => _network._enabledExtensionsByPlayer.ContainsKey(playerId);

        // The same players Players lists: the local one, and remote ones the host admitted.
        private bool IsKnownPlayer(int playerId)
            => IsConnected && (playerId == _network.LocalPlayerId ||
                               (_network._remotePlayers.ContainsKey(playerId) && IsAdmitted(playerId)));

        private static PlayerActivity ToActivity(PlayerState state) => state switch
        {
            PlayerState.InMenu => PlayerActivity.InMenu,
            PlayerState.Loading => PlayerActivity.Loading,
            PlayerState.InGame => PlayerActivity.InGame,
            PlayerState.Bivouac => PlayerActivity.Bivouac,
            _ => PlayerActivity.Unknown,
        };

        private static LobbyMode ToLobbyMode(MultiplayerMode mode) => mode switch
        {
            MultiplayerMode.RopeTeam => LobbyMode.RopeTeam,
            MultiplayerMode.FreeSolo => LobbyMode.FreeSolo,
            MultiplayerMode.Race => LobbyMode.Race,
            _ => LobbyMode.Other,
        };

        private static LobbyWorld ToLobbyWorld(ClimbWorld world) => world switch
        {
            ClimbWorld.Kami => LobbyWorld.Kami,
            ClimbWorld.Lamu => LobbyWorld.Lamu,
            ClimbWorld.Haken => LobbyWorld.Haken,
            ClimbWorld.Ruka => LobbyWorld.Ruka,
            _ => LobbyWorld.Other,
        };

        public void SendCommand(ClientExtensionCommand command)
            => _network.SendSteamPacketToHost(PacketId.ClientExtensionCommand, command, reliable: true);

        public void BroadcastEvent(ServerExtensionEvent multiplayerEvent, string extensionId)
        {
            bool paced = IsPaced(extensionId);
            foreach (var playerId in PlayersWith(extensionId, exceptPlayerId: 0))
                _network.ExtensionTraffic.Send(playerId, multiplayerEvent, paced);
        }

        public void SendEvent(ServerExtensionEvent multiplayerEvent, string extensionId, int playerId)
        {
            if (playerId == LocalPlayerId || !IsExtensionEnabled(extensionId, playerId)) return;
            _network.ExtensionTraffic.Send(playerId, multiplayerEvent, IsPaced(extensionId));
        }

        public void BroadcastState(ServerExtensionState state, string extensionId)
        {
            bool paced = IsPaced(extensionId);
            foreach (var playerId in PlayersWith(extensionId, exceptPlayerId: 0))
                _network.ExtensionTraffic.Send(playerId, state, paced);
        }

        public void SendStream(string extensionId, string streamId, byte[] payload)
        {
            if (!IsHost)
            {
                _network.SendSteamPacketToHost(PacketId.ClientExtensionStream, new ClientExtensionStream
                {
                    ExtensionId = extensionId,
                    StreamId = streamId,
                    Payload = payload,
                }, reliable: false);
                return;
            }

            RelayStream(new ServerExtensionStream
            {
                FromPlayerId = LocalPlayerId,
                ExtensionId = extensionId,
                StreamId = streamId,
                Payload = payload,
            }, exceptPlayerId: 0);
        }

        internal void RelayStream(ServerExtensionStream stream, int exceptPlayerId)
        {
            foreach (var playerId in PlayersWith(stream.ExtensionId, exceptPlayerId))
                _network.SteamSink.SendTo(playerId, PacketId.ServerExtensionStream, stream,
                    NetReliability.UnreliableSequenced);
        }

        // Remote players the host admitted with this extension.
        private IEnumerable<int> PlayersWith(string extensionId, int exceptPlayerId)
        {
            foreach (var pair in _network._enabledExtensionsByPlayer)
            {
                if (pair.Key == _network.LocalPlayerId || pair.Key == exceptPlayerId ||
                    !pair.Value.Contains(extensionId))
                    continue;
                yield return pair.Key;
            }
        }

        public void ReportExtensionFailure(string extensionId, string message)
            => ModLog.Warning($"[Extensions:{extensionId}] {message}");
    }
}
