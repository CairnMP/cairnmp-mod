using System;
using System.Collections.Generic;
using System.IO;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Networking.Authoritative;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class PitonAuthorityTests
{
    [Fact]
    public void ZeroSourceIdsCannotProduceAnUnresolvableSnapshot()
    {
        var sink = new RecordingSink();
        var spawns = 0;
        var authority = new PitonAuthority(sink, _ => spawns++, _ => { });
        PlaceFromClient(authority, playerId: 10, clientPitonId: 0);
        authority.HandleHostPitonPlaced(1, new ClientPitonPlaced {
            PitonId = 0, RotW = 1, Quality = 1, PitonHp = 100, ItemId = 5, RopeOwnerId = 1 });
        authority.SendSnapshotTo(20);
        Assert.Equal(0, spawns); Assert.Empty(sink.Broadcasts); Assert.Empty(sink.Sends);
    }

    [Fact]
    public void StationIdentityUsesThePlacersSourceIdAndIsWithdrawnWithThePiton()
    {
        var sink = new RecordingSink();
        var authority = new PitonAuthority(sink, _ => { }, _ => { });
        PlaceFromClient(authority, playerId: 10, clientPitonId: 7);
        PlaceFromClient(authority, playerId: 20, clientPitonId: 7);
        Assert.True(authority.TryGetPiton(10, 7, out var first));
        Assert.True(authority.TryGetPiton(20, 7, out var second));
        Assert.Equal(7u, first.SourcePitonId); Assert.Equal(7u, second.SourcePitonId);
        Assert.NotEqual(first.PitonId, second.PitonId);
        Assert.False(authority.TryGetPiton(10, 0, out _));
        authority.HandleHostPitonRemoved(10, 7);
        Assert.False(authority.TryGetPiton(10, 7, out _));
        Assert.True(authority.TryGetPiton(20, 7, out _));
        authority.Reset();
        Assert.False(authority.TryGetPiton(20, 7, out _));
    }

    [Fact]
    public void RepeatedPlacementHasNoAdditionalSpawnOrBroadcast()
    {
        var sink = new RecordingSink();
        var spawns = 0;
        var authority = new PitonAuthority(sink, _ => spawns++, _ => { });
        for (var i = 0; i < 1000; i++) PlaceFromClient(authority, 10, 7);
        Assert.Equal(1, spawns);
        Assert.Single(sink.Broadcasts);
        authority.SendSnapshotTo(20);
        Assert.Single(sink.Sends);
    }

    [Fact]
    public void PlacementQuotaSurvivesSnapshotAndReleasesOnDeparture()
    {
        var sink = new RecordingSink();
        double time = 0;
        var removed = 0;
        var authority = new PitonAuthority(sink, _ => { }, _ => removed++, () => time);
        for (uint id = 1; id <= 150; id++)
        {
            time++;
            PlaceFromClient(authority, 10, id);
        }
        Assert.Equal(PitonAuthority.MaxPitonsPerPlayer, sink.Broadcasts.Count);
        authority.SendSnapshotTo(20);
        Assert.Equal(PitonAuthority.MaxPitonsPerPlayer, sink.Sends.Count);
        authority.RemovePlayer(10);
        Assert.Equal(PitonAuthority.MaxPitonsPerPlayer, removed);
        sink.Sends.Clear();
        authority.SendSnapshotTo(20);
        Assert.Empty(sink.Sends);
        PlaceFromClient(authority, 10, 1);
        authority.SendSnapshotTo(20);
        Assert.Single(sink.Sends);
    }

    [Fact]
    public void UniqueIdFloodIsRateLimitedBeforeNativeSpawn()
    {
        var sink = new RecordingSink();
        var spawns = 0;
        var authority = new PitonAuthority(sink, _ => spawns++, _ => { }, () => 0);
        for (uint id = 1; id <= 1000; id++) PlaceFromClient(authority, 10, id);
        Assert.Equal(16, spawns);
        PlaceFromClient(authority, 20, 1);
        Assert.Equal(17, spawns);
    }

    [Fact]
    public void SameClientIdFromDifferentPlayersGetsDistinctAuthoritativeIds()
    {
        var sink = new RecordingSink();
        var authority = new PitonAuthority(sink, _ => { }, _ => { });

        PlaceFromClient(authority, playerId: 10, clientPitonId: 1);
        PlaceFromClient(authority, playerId: 20, clientPitonId: 1);

        Assert.Equal(2, sink.Broadcasts.Count);
        var first = Assert.IsType<ServerPitonPlaced>(sink.Broadcasts[0].Packet);
        var second = Assert.IsType<ServerPitonPlaced>(sink.Broadcasts[1].Packet);
        Assert.NotEqual(first.PitonId, second.PitonId);
        Assert.Equal(10, first.FromPlayerId);
        Assert.Equal(20, second.FromPlayerId);
    }

    [Fact]
    public void SnapshotReplaysCommittedPitonsToOnePlayer()
    {
        var sink = new RecordingSink();
        var authority = new PitonAuthority(sink, _ => { }, _ => { });
        PlaceFromClient(authority, playerId: 10, clientPitonId: 7);

        authority.SendSnapshotTo(30);

        var sent = Assert.Single(sink.Sends);
        Assert.Equal(30, sent.TargetPlayerId);
        Assert.Equal(PacketId.ServerPitonPlaced, sent.Id);
        Assert.IsType<ServerPitonPlaced>(sent.Packet);
    }

    [Fact]
    public void APitonTakenUpByAnotherClimberLeavesEveryWorldIncludingItsOwners()
    {
        var sink = new RecordingSink();
        var despawned = new List<uint>();
        var authority = new PitonAuthority(sink, _ => { }, removed => despawned.Add(removed.PitonId));
        PlaceFromClient(authority, playerId: 10, clientPitonId: 7);
        var authId = ((ServerPitonPlaced)sink.Broadcasts[0].Packet).PitonId;

        Send(authority, 20, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });

        // The host's own copy goes, and every other peer is told — but not the one who took it.
        Assert.Equal(new[] { authId }, despawned);
        var removal = sink.Broadcasts[1];
        Assert.Equal(PacketId.ServerPitonRemoved, removal.Id);
        Assert.Equal(20, removal.ExceptPlayerId);
        // The owner hears it under their own id, the only one they know.
        var told = Assert.Single(sink.Sends);
        Assert.Equal(10, told.TargetPlayerId);
        var recovered = Assert.IsType<ServerPitonRecovered>(told.Packet);
        Assert.Equal(7u, recovered.PitonId);
        Assert.Equal(20, recovered.ByPlayerId);

        sink.Sends.Clear();
        authority.SendSnapshotTo(30);
        Assert.Empty(sink.Sends);
    }

    [Fact]
    public void TheHostsOwnPitonTakenUpByAClientComesOffTheHostsLifeline()
    {
        var sink = new RecordingSink();
        var recoveredLocally = new List<uint>();
        var despawned = 0;
        var authority = new PitonAuthority(sink, _ => { }, _ => despawned++, null, recoveredLocally.Add);
        authority.HandleHostPitonPlaced(1, Placement(clientPitonId: 3, ropeOwnerId: 1));
        var authId = ((ServerPitonPlaced)sink.Broadcasts[0].Packet).PitonId;

        Send(authority, 20, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });

        Assert.Equal(new[] { 3u }, recoveredLocally);
        Assert.Equal(0, despawned);
        Assert.Empty(sink.Sends);
    }

    [Fact]
    public void TheHostTakingUpAClientsPitonDoesNotRemoveItFromItsOwnWorldTwice()
    {
        var sink = new RecordingSink();
        var despawned = 0;
        var authority = new PitonAuthority(sink, _ => { }, _ => despawned++);
        PlaceFromClient(authority, playerId: 10, clientPitonId: 7);
        var authId = ((ServerPitonPlaced)sink.Broadcasts[0].Packet).PitonId;

        authority.HandleHostPitonRecovered(1, authId);

        Assert.Equal(0, despawned);
        Assert.Equal(10, Assert.Single(sink.Sends).TargetPlayerId);
    }

    [Fact]
    public void TakingUpAPitonNobodyHasIsIgnored()
    {
        var sink = new RecordingSink();
        var authority = new PitonAuthority(sink, _ => { }, _ => { });

        Send(authority, 20, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = 99 });

        Assert.Empty(sink.Broadcasts);
        Assert.Empty(sink.Sends);
    }

    [Fact]
    public void LocalReplayCopiesThePartnersPitonsAndNotTheHostsOwn()
    {
        var sink = new RecordingSink();
        var authority = new PitonAuthority(sink, _ => { }, _ => { });
        authority.HandleHostPitonPlaced(1, Placement(clientPitonId: 3, ropeOwnerId: 1));
        PlaceFromClient(authority, playerId: 10, clientPitonId: 7);

        var copies = new List<ServerPitonPlaced>();
        authority.CopyForLocalReplay(localPlayerId: 1, copies);

        var copy = Assert.Single(copies);
        Assert.Equal(10, copy.FromPlayerId);
        Assert.False(PitonAuthority.IsOtherClimbersPiton(1, 1));
        Assert.True(PitonAuthority.IsOtherClimbersPiton(10, 1));
    }

    [Fact]
    public void APitonGoesOnlyOnALifelineThePlacerIsTiedBehind()
    {
        var sink = new RecordingSink();
        var links = new List<(int Owner, int Next)> { (10, 20) };
        var authority = new PitonAuthority(sink, _ => { }, _ => { }, () => 0, null, () => links, null);

        PlaceFromClient(authority, playerId: 30, clientPitonId: 1, ropeOwnerId: 10);
        PlaceFromClient(authority, playerId: 10, clientPitonId: 2, ropeOwnerId: 20);
        PlaceFromClient(authority, playerId: 20, clientPitonId: 3, ropeOwnerId: 0);
        Assert.Empty(sink.Broadcasts);

        PlaceFromClient(authority, playerId: 20, clientPitonId: 4, ropeOwnerId: 10);
        PlaceFromClient(authority, playerId: 30, clientPitonId: 5, ropeOwnerId: 30);
        Assert.Equal(2, sink.Broadcasts.Count);
        Assert.Equal(10, ((ServerPitonPlaced)sink.Broadcasts[0].Packet).RopeOwnerId);
    }

    [Fact]
    public void ATiedRopesPitonIsTakenUpOnlyFromThatRopeAndWithinReach()
    {
        var sink = new RecordingSink();
        var links = new List<(int Owner, int Next)> { (10, 20) };
        var positions = new Dictionary<int, (float X, float Y, float Z)>
        {
            [20] = (1f, 2f, 3f + RopeChainRules.RecoverReachMeters + 1f),
            [30] = (1f, 2f, 3f),
        };
        bool Position(int id, out float x, out float y, out float z)
        {
            var known = positions.TryGetValue(id, out var p);
            (x, y, z) = p;
            return known;
        }

        var authority = new PitonAuthority(sink, _ => { }, _ => { }, () => 0, null, () => links, Position);
        PlaceFromClient(authority, playerId: 10, clientPitonId: 7, ropeOwnerId: 10);
        var authId = ((ServerPitonPlaced)sink.Broadcasts[0].Packet).PitonId;

        // Another rope's climber, standing on it, cannot take it.
        Send(authority, 30, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });
        // The partner is on that rope, but too far away.
        Send(authority, 20, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });
        // An unknown position is out of reach.
        Send(authority, 40, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });
        Assert.Single(sink.Broadcasts);

        positions[20] = (1f, 2f, 3f);
        Send(authority, 20, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });
        Assert.Equal(PacketId.ServerPitonRemoved, sink.Broadcasts[1].Id);
    }

    [Fact]
    public void TheRopesOwnerTakesUpAPitonOnTheirRopeFromAfar()
    {
        var sink = new RecordingSink();
        var links = new List<(int Owner, int Next)>();
        bool FarAway(int id, out float x, out float y, out float z)
        {
            (x, y, z) = (1f, 2f, 3f + RopeChainRules.RecoverReachMeters + 50f);
            return true;
        }

        var refusals = new List<string>();
        var authority = new PitonAuthority(sink, _ => { }, _ => { }, () => 0, null, () => links, FarAway,
            (_, _, reason) => refusals.Add(reason));
        // The partner clipped it into player 10's rope while tied; they have since untied.
        links.Add((10, 20));
        PlaceFromClient(authority, playerId: 20, clientPitonId: 7, ropeOwnerId: 10);
        links.Clear();
        var authId = ((ServerPitonPlaced)sink.Broadcasts[0].Packet).PitonId;

        Send(authority, 30, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });
        Assert.Equal(new[] { "out of reach" }, refusals);

        Send(authority, 10, PacketId.ClientPitonRecovered, new ClientPitonRecovered { PitonId = authId });
        Assert.Equal(PacketId.ServerPitonRemoved, sink.Broadcasts[1].Id);
        Assert.Single(refusals);
    }

    private static ClientPitonPlaced Placement(uint clientPitonId, int ropeOwnerId) => new()
    {
        PitonId = clientPitonId,
        PosX = 1f,
        PosY = 2f,
        PosZ = 3f,
        RotW = 1f,
        Quality = 1,
        PitonHp = 100,
        ItemId = 5,
        RopeOwnerId = ropeOwnerId,
    };

    private static void Send(PitonAuthority authority, int playerId, PacketId id, IPacket packet)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            packet.Serialize(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        authority.OnClientPacket(playerId, id, reader);
    }

    private static void PlaceFromClient(PitonAuthority authority, int playerId, uint clientPitonId)
        => PlaceFromClient(authority, playerId, clientPitonId, ropeOwnerId: playerId);

    private static void PlaceFromClient(PitonAuthority authority, int playerId, uint clientPitonId, int ropeOwnerId)
        => Send(authority, playerId, PacketId.ClientPitonPlaced, Placement(clientPitonId, ropeOwnerId));

    private sealed class RecordingSink : IAuthoritativeSink
    {
        internal readonly List<(int TargetPlayerId, PacketId Id, IPacket Packet)> Sends = new();
        internal readonly List<(PacketId Id, IPacket Packet, int ExceptPlayerId)> Broadcasts = new();

        public IReadOnlyCollection<int> ConnectedPlayerIds => Array.Empty<int>();

        public void SendTo(int playerId, PacketId id, IPacket packet, NetReliability reliability)
            => Sends.Add((playerId, id, packet));

        public void Broadcast(PacketId id, IPacket packet, int exceptPlayerId, NetReliability reliability)
            => Broadcasts.Add((id, packet, exceptPlayerId));
    }
}
