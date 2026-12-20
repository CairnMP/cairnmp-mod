using System;
using System.Collections.Generic;
using System.Linq;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Networking.Authoritative;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class ExtensionOutboxTests
{
    private const int Client = 2;
    private double _now;

    [Fact]
    public void SmallTrafficLeavesAtOnce()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);

        outbox.Send(Client, State("com.example.gym", "score", 1, 100), paced: true);
        outbox.Send(Client, Event("com.example.gym"), paced: true);

        Assert.Equal(
            new[] { PacketId.ServerExtensionState, PacketId.ServerExtensionEvent },
            sink.Sends.Select(send => send.Id));
    }

    [Fact]
    public void ALargeStateIsChunkedAndPaced()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);

        outbox.Send(Client, State("com.example.gym", "layout", 1, Protocol.MaxExtensionStateBytes), paced: true);
        int sentAtOnce = sink.Sends.Count;
        RunFrames(outbox, seconds: 1);
        int sentAfterOneSecond = sink.Sends.Count;
        RunFrames(outbox, seconds: 10);

        Assert.All(sink.Sends, send => Assert.Equal(PacketId.ServerExtensionStateChunk, send.Id));
        Assert.InRange(sentAtOnce, 1, 5);
        Assert.InRange(sentAfterOneSecond - sentAtOnce, 7, 8);
        Assert.Equal(Protocol.MaxExtensionStateBytes / Protocol.ExtensionStateChunkBytes, sink.Sends.Count);
    }

    [Fact]
    public void UnpacedTrafficIsNeverHeldBack()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);

        outbox.Send(Client, State("cairnmp.core", "big", 1, Protocol.MaxExtensionStateBytes), paced: false);

        Assert.Equal(Protocol.MaxExtensionStateBytes / Protocol.ExtensionStateChunkBytes, sink.Sends.Count);
    }

    [Fact]
    public void OneModsTransferDoesNotHoldBackAnother()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);
        outbox.Send(Client, State("com.example.gym", "layout", 1, Protocol.MaxExtensionStateBytes), paced: true);

        outbox.Send(Client, Event("com.example.race"), paced: true);
        RunFrames(outbox, seconds: 0.2);

        int eventIndex = sink.Sends.FindIndex(send => send.Id == PacketId.ServerExtensionEvent);
        Assert.InRange(eventIndex, 0, sink.Sends.Count - 1);
        Assert.True(sink.Sends.Count - eventIndex > 1, "chunks of the other mod still follow the event");
    }

    [Fact]
    public void AModsTrafficKeepsItsOrderBehindItsOwnTransfer()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);
        outbox.Send(Client, State("com.example.gym", "layout", 1, Protocol.MaxExtensionStateBytes), paced: true);

        outbox.Send(Client, Event("com.example.gym"), paced: true);
        RunFrames(outbox, seconds: 10);

        Assert.Equal(PacketId.ServerExtensionEvent, sink.Sends[^1].Id);
    }

    [Fact]
    public void ANewerValueReplacesTheRestOfAnOlderOne()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);
        outbox.Send(Client, State("com.example.gym", "layout", 1, Protocol.MaxExtensionStateBytes), paced: true);
        int olderChunksSent = sink.Sends.Count;

        outbox.Send(Client, State("com.example.gym", "layout", 2, 100), paced: true);
        RunFrames(outbox, seconds: 10);

        var afterward = sink.Sends.Skip(olderChunksSent).ToList();
        var single = Assert.Single(afterward);
        Assert.Equal(2UL, ((ServerExtensionState)single.Packet).Revision);
    }

    [Fact]
    public void AModFarBehindIsBacklogged()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);

        for (int i = 0; i < 9; i++)
            outbox.Send(Client, State("com.example.gym", $"layout-{i}", 1, Protocol.MaxExtensionStateBytes), paced: true);

        Assert.True(outbox.IsBacklogged("com.example.gym"));
        Assert.False(outbox.IsBacklogged("com.example.race"));
        RunFrames(outbox, seconds: 10);
        Assert.False(outbox.IsBacklogged("com.example.gym"));
    }

    [Fact]
    public void ALeavingClientTakesItsQueueAlong()
    {
        var sink = new RecordingSink();
        var outbox = new ExtensionOutbox(sink, () => _now);
        for (int i = 0; i < 9; i++)
            outbox.Send(Client, State("com.example.gym", $"layout-{i}", 1, Protocol.MaxExtensionStateBytes), paced: true);
        int sentBeforeLeave = sink.Sends.Count;

        outbox.RemoveClient(Client);
        RunFrames(outbox, seconds: 10);

        Assert.False(outbox.IsBacklogged("com.example.gym"));
        Assert.Equal(sentBeforeLeave, sink.Sends.Count);
    }

    // The game flushes once a frame; the budget never banks more than one burst between two.
    private void RunFrames(ExtensionOutbox outbox, double seconds)
    {
        const double frame = 1.0 / 60;
        for (double elapsed = 0; elapsed < seconds; elapsed += frame)
        {
            _now += frame;
            outbox.Flush();
        }
    }

    private static ServerExtensionState State(string extensionId, string stateId, ulong revision, int length) => new()
    {
        ExtensionId = extensionId,
        StateId = stateId,
        Revision = revision,
        Payload = new byte[length],
    };

    private static ServerExtensionEvent Event(string extensionId) => new()
    {
        ExtensionId = extensionId,
        EventId = "announced",
        Payload = new byte[] { 1 },
    };

    private sealed class RecordingSink : IAuthoritativeSink
    {
        internal readonly List<(int TargetPlayerId, PacketId Id, IPacket Packet)> Sends = new();

        public IReadOnlyCollection<int> ConnectedPlayerIds => Array.Empty<int>();

        public void SendTo(int playerId, PacketId id, IPacket packet, NetReliability reliability)
            => Sends.Add((playerId, id, packet));

        public void Broadcast(PacketId id, IPacket packet, int exceptPlayerId, NetReliability reliability)
            => throw new InvalidOperationException("The outbox only sends to one client at a time.");
    }
}
