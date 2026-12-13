using System;
using System.Collections.Generic;
using System.IO;
using CairnMultiplayer.Shared;

namespace CairnMultiplayerMod.Internal.Networking.Authoritative;

/// <summary>
/// Transport-independent authority for piton state. It validates client requests, assigns
/// collision-free ids, owns the late-join snapshot and emits committed packets through a sink.
/// </summary>
internal sealed class PitonAuthority
{
    private readonly IAuthoritativeSink _sink;
    private readonly Action<ServerPitonPlaced> _onLocalPitonSpawn;
    private readonly Action<ServerPitonRemoved> _onLocalPitonDespawn;
    private readonly Action<uint> _onLocalPitonRecovered;

    private readonly Dictionary<uint, ServerPitonPlaced> _pitons = new();
    // (placer playerId, placer's LOCAL id) -> authoritative id. Makes assignment
    // idempotent and removal translatable without depending on the client's local id.
    private readonly Dictionary<(int playerId, uint clientId), uint> _authIdByClient = new();
    // Placed by the host itself: in the host's world they are its own, not remote copies.
    private readonly HashSet<uint> _hostOwned = new();
    private uint _nextAuthId = 1;
    internal const int MaxPitonsPerPlayer = 128;
    internal const int MaxPitonsPerSession = 1024;
    private readonly PeerBudget _placementBudget;
    private readonly PeerBudget _recoveryBudget;
    private readonly Func<IReadOnlyList<(int Owner, int Next)>> _ropeLinks;
    private readonly ClimberPosition _climberPosition;
    private readonly Action<int, uint, string> _onTakeRefused;

    /// <summary>Where the host last saw a climber. False when it has no pose for them.</summary>
    internal delegate bool ClimberPosition(int playerId, out float x, out float y, out float z);

    private static readonly IReadOnlyList<(int Owner, int Next)> NoLinks = Array.Empty<(int Owner, int Next)>();

    internal PitonAuthority(IAuthoritativeSink sink,
        Action<ServerPitonPlaced> onLocalPitonSpawn,
        Action<ServerPitonRemoved> onLocalPitonDespawn)
        : this(sink, onLocalPitonSpawn, onLocalPitonDespawn, null) { }

    internal PitonAuthority(IAuthoritativeSink sink,
        Action<ServerPitonPlaced> onLocalPitonSpawn,
        Action<ServerPitonRemoved> onLocalPitonDespawn, Func<double> clock)
        : this(sink, onLocalPitonSpawn, onLocalPitonDespawn, clock, null) { }

    internal PitonAuthority(IAuthoritativeSink sink,
        Action<ServerPitonPlaced> onLocalPitonSpawn,
        Action<ServerPitonRemoved> onLocalPitonDespawn, Func<double> clock,
        Action<uint> onLocalPitonRecovered)
        : this(sink, onLocalPitonSpawn, onLocalPitonDespawn, clock, onLocalPitonRecovered, null, null) { }

    /// <param name="onLocalPitonRecovered">A client took up one of the host's own pitons;
    /// receives the host's local id for it.</param>
    /// <param name="ropeLinks">The rope segments the host has accepted. Null treats every
    /// climber as untied.</param>
    /// <param name="climberPosition">Where each climber is, for the reach of a take-up. Null
    /// skips the reach check.</param>
    /// <param name="onTakeRefused">A take-up was refused: the taker, the host's piton id and
    /// why. For the log only.</param>
    internal PitonAuthority(IAuthoritativeSink sink,
        Action<ServerPitonPlaced> onLocalPitonSpawn,
        Action<ServerPitonRemoved> onLocalPitonDespawn, Func<double> clock,
        Action<uint> onLocalPitonRecovered,
        Func<IReadOnlyList<(int Owner, int Next)>> ropeLinks,
        ClimberPosition climberPosition,
        Action<int, uint, string> onTakeRefused = null)
    {
        _onTakeRefused = onTakeRefused;
        _placementBudget = new PeerBudget(16, 2, clock);
        _recoveryBudget = new PeerBudget(16, 2, clock);
        _sink = sink;
        _onLocalPitonSpawn = onLocalPitonSpawn;
        _onLocalPitonDespawn = onLocalPitonDespawn;
        _onLocalPitonRecovered = onLocalPitonRecovered;
        _ropeLinks = ropeLinks;
        _climberPosition = climberPosition;
    }

    private IReadOnlyList<(int Owner, int Next)> Links => _ropeLinks?.Invoke() ?? NoLinks;

    public void OnClientPacket(int playerId, PacketId id, BinaryReader payload)
    {
        switch (id)
        {
            case PacketId.ClientPitonPlaced:
                {
                    var pkt = new ClientPitonPlaced();
                    pkt.Deserialize(payload);
                    if (!PacketValidation.IsValidPitonPayload(pkt.PosX, pkt.PosY, pkt.PosZ,
                            pkt.RotX, pkt.RotY, pkt.RotZ, pkt.RotW, pkt.Quality, pkt.PitonHp, pkt.ItemId))
                        return;
                    Place(playerId, pkt.PitonId, ToServerPlaced(playerId, pkt), spawnLocalGhost: true, exceptPlayerId: playerId);
                    break;
                }
            case PacketId.ClientPitonRemoved:
                {
                    var pkt = new ClientPitonRemoved();
                    pkt.Deserialize(payload);
                    Remove(playerId, pkt.PitonId, despawnLocalGhost: true, exceptPlayerId: playerId);
                    break;
                }
            case PacketId.ClientPitonRecovered:
                {
                    var pkt = new ClientPitonRecovered();
                    pkt.Deserialize(payload);
                    Recover(playerId, pkt.PitonId, requesterIsHost: false);
                    break;
                }
        }
    }

    /// <summary>A piton placed by another climber. This climber's own stays out of the replica list.</summary>
    internal static bool IsOtherClimbersPiton(int fromPlayerId, int localPlayerId)
        => fromPlayerId != localPlayerId;

    /// <summary>Only pitons need this legacy snapshot; feature state has its own replay path.</summary>
    public void SendSnapshotTo(int playerId)
    {
        foreach (var pkt in _pitons.Values)
            _sink.SendTo(playerId, PacketId.ServerPitonPlaced, pkt, NetReliability.ReliableOrdered);
    }

    /// <summary>
    /// Pitons this host should create on its own wall after a new tie. Skips the host's own,
    /// which are already in the rock, and anything placed by <paramref name="localPlayerId"/>.
    /// </summary>
    internal void CopyForLocalReplay(int localPlayerId, List<ServerPitonPlaced> into)
    {
        into.Clear();
        foreach (var pkt in _pitons.Values)
        {
            if (_hostOwned.Contains(pkt.PitonId)) continue;
            if (!IsOtherClimbersPiton(pkt.FromPlayerId, localPlayerId)) continue;
            into.Add(pkt);
        }
    }


    public void HandleHostPitonPlaced(int hostPlayerId, ClientPitonPlaced packet)
    {
        if (!PacketValidation.IsValidPitonPayload(
                packet.PosX, packet.PosY, packet.PosZ,
                packet.RotX, packet.RotY, packet.RotZ, packet.RotW,
                packet.Quality, packet.PitonHp, packet.ItemId))
            return;
        Place(hostPlayerId, packet.PitonId, ToServerPlaced(hostPlayerId, packet), spawnLocalGhost: false, exceptPlayerId: 0);
    }

    public void HandleHostPitonRemoved(int hostPlayerId, uint clientPitonId)
        => Remove(hostPlayerId, clientPitonId, despawnLocalGhost: false, exceptPlayerId: 0);

    public void HandleHostPitonRecovered(int hostPlayerId, uint pitonId)
        => Recover(hostPlayerId, pitonId, requesterIsHost: true);

    internal bool TryGetPiton(int owner, uint sourceId, out ServerPitonPlaced placed)
    {
        placed = default;
        return sourceId != 0 && _authIdByClient.TryGetValue((owner, sourceId), out var authoritativeId)
            && _pitons.TryGetValue(authoritativeId, out placed) && placed.PitonHp > 0;
    }

    public void Reset()
    {
        _pitons.Clear();
        _authIdByClient.Clear();
        _hostOwned.Clear();
        _nextAuthId = 1;
        _placementBudget.Clear();
        _recoveryBudget.Clear();
    }

    internal void RemovePlayer(int playerId)
    {
        var ids = new List<uint>();
        foreach (var key in _authIdByClient.Keys)
            if (key.playerId == playerId) ids.Add(key.clientId);
        foreach (var id in ids) Remove(playerId, id, despawnLocalGhost: true, exceptPlayerId: playerId);
        _placementBudget.Remove(playerId);
        _recoveryBudget.Remove(playerId);
    }


    private void Place(int playerId, uint clientId, ServerPitonPlaced fields, bool spawnLocalGhost, int exceptPlayerId)
    {
        if (playerId < 0 || clientId == 0) return;
        if (!RopeChainRules.MayPlaceOnRopeOf(playerId, fields.RopeOwnerId, Links)) return;
        if (_authIdByClient.ContainsKey((playerId, clientId))) return;
        if (_pitons.Count >= MaxPitonsPerSession || _nextAuthId == uint.MaxValue) return;
        var owned = 0;
        foreach (var key in _authIdByClient.Keys)
            if (key.playerId == playerId) owned++;
        if (owned >= MaxPitonsPerPlayer || !_placementBudget.Take(playerId)) return;
        fields.SourcePitonId = clientId;
        fields.PitonId = ResolveAuthId(playerId, clientId);
        _pitons[fields.PitonId] = fields;
        if (!spawnLocalGhost) _hostOwned.Add(fields.PitonId);
        if (spawnLocalGhost) _onLocalPitonSpawn?.Invoke(fields);
        _sink.Broadcast(PacketId.ServerPitonPlaced, fields, exceptPlayerId, NetReliability.ReliableOrdered);
    }

    private void Remove(int playerId, uint clientId, bool despawnLocalGhost, int exceptPlayerId)
    {
        if (!_authIdByClient.TryGetValue((playerId, clientId), out var authId))
            return;
        _authIdByClient.Remove((playerId, clientId));
        _pitons.Remove(authId);
        _hostOwned.Remove(authId);
        var outPkt = new ServerPitonRemoved { FromPlayerId = playerId, PitonId = authId };
        if (despawnLocalGhost) _onLocalPitonDespawn?.Invoke(outPkt);
        _sink.Broadcast(PacketId.ServerPitonRemoved, outPkt, exceptPlayerId, NetReliability.ReliableOrdered);
    }

    /// <summary>
    /// A climber took up a piton they did not place. It leaves every other world, its
    /// owner's included — the owner through the one id they know it by. Left alone, the
    /// owner could take it up a second time and the piton would be in two bags at once.
    /// </summary>
    private void Recover(int requesterId, uint authId, bool requesterIsHost)
    {
        if (!_pitons.TryGetValue(authId, out var placed))
        {
            _onTakeRefused?.Invoke(requesterId, authId, "unknown piton");
            return;
        }

        (int playerId, uint clientId) owner = default;
        var found = false;
        foreach (var pair in _authIdByClient)
        {
            if (pair.Value != authId) continue;
            owner = pair.Key;
            found = true;
            break;
        }
        if (!found) return;

        if (owner.playerId == requesterId)
        {
            Remove(owner.playerId, owner.clientId, despawnLocalGhost: !requesterIsHost, exceptPlayerId: requesterId);
            return;
        }
        var refusal = TakeRefusal(requesterId, placed);
        if (refusal != null)
        {
            _onTakeRefused?.Invoke(requesterId, authId, refusal);
            return;
        }

        var hostOwned = _hostOwned.Remove(authId);
        _authIdByClient.Remove(owner);
        _pitons.Remove(authId);

        var removed = new ServerPitonRemoved { FromPlayerId = owner.playerId, PitonId = authId };
        // The host's own world, unless the host is the one who took it up.
        if (!requesterIsHost)
        {
            if (hostOwned) _onLocalPitonRecovered?.Invoke(owner.clientId);
            else _onLocalPitonDespawn?.Invoke(removed);
        }

        _sink.Broadcast(PacketId.ServerPitonRemoved, removed, requesterId, NetReliability.ReliableOrdered);
        if (!hostOwned)
            _sink.SendTo(owner.playerId, PacketId.ServerPitonRecovered,
                new ServerPitonRecovered { ByPlayerId = requesterId, PitonId = owner.clientId },
                NetReliability.ReliableOrdered);
    }

    /// <summary>Why a take-up is refused, or null when it stands.</summary>
    private string TakeRefusal(int requesterId, ServerPitonPlaced placed)
    {
        if (!RopeChainRules.MayTakeFromRopeOf(requesterId, placed.RopeOwnerId, Links)) return "not on the taker's rope";
        // Climbot collects along its climber's rope, far from them: a piton on the taker's
        // own rope is theirs to take from anywhere.
        if (placed.RopeOwnerId != requesterId && !WithinReach(requesterId, placed)) return "out of reach";
        return _recoveryBudget.Take(requesterId) ? null : "rate limit";
    }

    private bool WithinReach(int playerId, ServerPitonPlaced placed)
    {
        if (_climberPosition == null) return true;
        if (!_climberPosition(playerId, out var x, out var y, out var z)) return false;
        var dx = x - placed.PosX;
        var dy = y - placed.PosY;
        var dz = z - placed.PosZ;
        var distanceSquared = dx * dx + dy * dy + dz * dz;
        return float.IsFinite(distanceSquared)
               && distanceSquared <= RopeChainRules.RecoverReachMeters * RopeChainRules.RecoverReachMeters;
    }

    private uint ResolveAuthId(int playerId, uint clientId)
    {
        if (_authIdByClient.TryGetValue((playerId, clientId), out var existing))
            return existing;
        var authId = _nextAuthId++;
        _authIdByClient[(playerId, clientId)] = authId;
        return authId;
    }

    private static ServerPitonPlaced ToServerPlaced(int playerId, ClientPitonPlaced pkt)
        => new ServerPitonPlaced
        {
            FromPlayerId = playerId,
            PosX = pkt.PosX,
            PosY = pkt.PosY,
            PosZ = pkt.PosZ,
            RotX = pkt.RotX,
            RotY = pkt.RotY,
            RotZ = pkt.RotZ,
            RotW = pkt.RotW,
            Quality = pkt.Quality,
            PitonHp = pkt.PitonHp,
            ItemId = pkt.ItemId,
            RopeOwnerId = pkt.RopeOwnerId,
        };
}
