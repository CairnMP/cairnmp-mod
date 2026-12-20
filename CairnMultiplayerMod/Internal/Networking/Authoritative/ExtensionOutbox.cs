#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using CairnMultiplayer.Shared;
using CairnMultiplayer.Shared.Extensions;

namespace CairnMultiplayerMod.Internal.Networking.Authoritative;

/// <summary>
/// Host-side delivery of extension states and events. Each (client, extension) pair has its own
/// queue, so a mod's states and events keep their order, and one mod's large transfer never
/// holds back another mod. The queues of a client take turns under one byte budget, so a
/// large state cannot crowd out the climbers' own sync. Unpaced traffic, from the extensions
/// that ship with CairnMP, leaves at once.
/// </summary>
internal sealed class ExtensionOutbox
{
    internal const int BytesPerSecond = 128 * 1024;
    internal const int BurstBytes = 64 * 1024;

    /// <summary>Queued bytes past which a mod's new commits wait until its clients catch up.</summary>
    internal const int MaxQueuedBytes = 8 * 1024 * 1024;

    // Ids, revision and length fields: pacing only needs an estimate.
    private const int PacketOverheadBytes = 64;

    private readonly IAuthoritativeSink _sink;
    private readonly Func<double> _now;
    private readonly Dictionary<int, ClientQueues> _clients = new();
    private int _queuedItems;

    internal ExtensionOutbox(IAuthoritativeSink sink, Func<double>? now = null)
    {
        _sink = sink;
        _now = now ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    }

    internal void Send(int playerId, ServerExtensionState state, bool paced)
    {
        if (!ExtensionStateChunks.NeedsChunks(state))
        {
            Deliver(playerId, state.ExtensionId, paced, new Item(PacketId.ServerExtensionState, state,
                state.Payload?.Length ?? 0, state.StateId, state.ScopePlayerId));
            return;
        }

        var chunks = ExtensionStateChunks.Split(state);
        var items = new Item[chunks.Length];
        for (int i = 0; i < chunks.Length; i++)
            items[i] = new Item(PacketId.ServerExtensionStateChunk, chunks[i], chunks[i].Data.Length,
                state.StateId, state.ScopePlayerId);
        Deliver(playerId, state.ExtensionId, paced, items);
    }

    internal void Send(int playerId, ServerExtensionEvent multiplayerEvent, bool paced)
        => Deliver(playerId, multiplayerEvent.ExtensionId, paced,
            new Item(PacketId.ServerExtensionEvent, multiplayerEvent, multiplayerEvent.Payload?.Length ?? 0));

    /// <summary>Sends what each client's budget allows. Called once per frame.</summary>
    internal void Flush()
    {
        if (_queuedItems == 0) return;
        foreach (var pair in _clients)
            Pump(pair.Key, pair.Value);
    }

    /// <summary>Whether a client is still far behind on this extension's traffic.</summary>
    internal bool IsBacklogged(string extensionId)
    {
        if (_queuedItems == 0) return false;
        foreach (var client in _clients.Values)
            if (client.Queues.TryGetValue(extensionId, out var queue) && queue.QueuedBytes > MaxQueuedBytes)
                return true;
        return false;
    }

    internal void RemoveClient(int playerId)
    {
        if (!_clients.Remove(playerId, out var client)) return;
        foreach (var queue in client.Queues.Values)
            _queuedItems -= queue.Items.Count;
    }

    internal void Clear()
    {
        _clients.Clear();
        _queuedItems = 0;
    }

    private void Deliver(int playerId, string extensionId, bool paced, params Item[] items)
    {
        if (!paced)
        {
            foreach (var item in items)
                _sink.SendTo(playerId, item.Id, item.Packet, NetReliability.ReliableOrdered);
            return;
        }

        var client = ClientFor(playerId);
        var queue = QueueFor(client, extensionId ?? "");
        if (items[0].StateId != null)
            DropOlderValues(queue, items[0].StateId!, items[0].ScopePlayerId);
        foreach (var item in items)
        {
            queue.Items.Add(item);
            queue.QueuedBytes += item.Cost;
            _queuedItems++;
        }
        Pump(playerId, client);
    }

    // A newer value of a state replaces whatever older value is still waiting, sent or not:
    // the client restarts on the newer revision, as a late joiner would.
    private void DropOlderValues(ExtensionQueue queue, string stateId, int scopePlayerId)
    {
        for (int i = queue.Items.Count - 1; i >= 0; i--)
        {
            var item = queue.Items[i];
            if (item.StateId != stateId || item.ScopePlayerId != scopePlayerId) continue;
            queue.Items.RemoveAt(i);
            queue.QueuedBytes -= item.Cost;
            _queuedItems--;
        }
    }

    private void Pump(int playerId, ClientQueues client)
    {
        double now = _now();
        client.Tokens = Math.Min(BurstBytes, client.Tokens + Math.Max(0, now - client.RefilledAt) * BytesPerSecond);
        client.RefilledAt = now;
        while (client.Tokens > 0 && TryTakeNext(client, out var item))
        {
            client.Tokens -= item.Cost;
            _sink.SendTo(playerId, item.Id, item.Packet, NetReliability.ReliableOrdered);
        }
    }

    private bool TryTakeNext(ClientQueues client, out Item item)
    {
        int count = client.Order.Count;
        for (int i = 0; i < count; i++)
        {
            int index = (client.NextQueue + i) % count;
            var queue = client.Order[index];
            if (queue.Items.Count == 0) continue;

            client.NextQueue = (index + 1) % count;
            item = queue.Items[0];
            queue.Items.RemoveAt(0);
            queue.QueuedBytes -= item.Cost;
            _queuedItems--;
            return true;
        }

        item = default;
        return false;
    }

    private ClientQueues ClientFor(int playerId)
    {
        if (_clients.TryGetValue(playerId, out var client)) return client;
        client = new ClientQueues(_now());
        _clients.Add(playerId, client);
        return client;
    }

    private static ExtensionQueue QueueFor(ClientQueues client, string extensionId)
    {
        if (client.Queues.TryGetValue(extensionId, out var queue)) return queue;
        queue = new ExtensionQueue();
        client.Queues.Add(extensionId, queue);
        client.Order.Add(queue);
        return queue;
    }

    private readonly struct Item
    {
        internal Item(PacketId id, IPacket packet, int payloadBytes, string? stateId = null, int scopePlayerId = 0)
        {
            Id = id;
            Packet = packet;
            Cost = payloadBytes + PacketOverheadBytes;
            StateId = stateId;
            ScopePlayerId = scopePlayerId;
        }

        internal PacketId Id { get; }
        internal IPacket Packet { get; }
        internal int Cost { get; }
        internal string? StateId { get; }
        internal int ScopePlayerId { get; }
    }

    private sealed class ExtensionQueue
    {
        internal List<Item> Items { get; } = new();
        internal long QueuedBytes { get; set; }
    }

    private sealed class ClientQueues
    {
        internal ClientQueues(double now) => RefilledAt = now;

        internal Dictionary<string, ExtensionQueue> Queues { get; } = new(StringComparer.Ordinal);
        internal List<ExtensionQueue> Order { get; } = new();
        internal int NextQueue { get; set; }
        internal double Tokens { get; set; } = BurstBytes;
        internal double RefilledAt { get; set; }
    }
}
