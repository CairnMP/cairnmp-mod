using System;
using System.Collections.Generic;

namespace CairnMultiplayer.Shared.Extensions;

/// <summary>Splits a replicated state too large for one packet into ordered chunks.</summary>
public static class ExtensionStateChunks
{
    public static bool NeedsChunks(ServerExtensionState state)
        => !state.Removed && (state.Payload?.Length ?? 0) > Protocol.MaxExtensionPayloadBytes;

    public static ServerExtensionStateChunk[] Split(ServerExtensionState state)
    {
        var payload = state.Payload ?? Array.Empty<byte>();
        if (payload.Length == 0 || payload.Length > Protocol.MaxExtensionStateBytes)
            throw new ArgumentException($"A chunked state holds 1 to {Protocol.MaxExtensionStateBytes} bytes, not {payload.Length}.");

        int chunkCount = (payload.Length + Protocol.ExtensionStateChunkBytes - 1) / Protocol.ExtensionStateChunkBytes;
        var chunks = new ServerExtensionStateChunk[chunkCount];
        for (int i = 0; i < chunkCount; i++)
        {
            int offset = i * Protocol.ExtensionStateChunkBytes;
            var data = new byte[Math.Min(Protocol.ExtensionStateChunkBytes, payload.Length - offset)];
            Buffer.BlockCopy(payload, offset, data, 0, data.Length);
            chunks[i] = new ServerExtensionStateChunk
            {
                ExtensionId = state.ExtensionId,
                StateId = state.StateId,
                ScopePlayerId = state.ScopePlayerId,
                Revision = state.Revision,
                TotalLength = payload.Length,
                Offset = offset,
                Data = data,
            };
        }
        return chunks;
    }
}

public enum StateChunkOutcome
{
    Pending,
    Completed,
    Dropped,
}

/// <summary>
/// Rebuilds chunked states on a client. Chunks of a revision arrive in order on the reliable
/// channel, so anything else means a broken or hostile host: the partial state is dropped
/// rather than guessed at.
/// </summary>
public sealed class ExtensionStateAssembler
{
    /// <summary>Bytes held across unfinished states. The host is a peer like any other.</summary>
    public const int MaxPendingBytes = 8 * 1024 * 1024;

    private readonly Dictionary<(string extensionId, string stateId, int scopePlayerId), PendingState> _pending = new();
    private int _pendingBytes;

    public StateChunkOutcome Add(ServerExtensionStateChunk chunk, out ServerExtensionState completed, out string reason)
    {
        completed = default;
        reason = "";
        if (!PacketValidation.IsValidExtensionStateChunk(chunk))
        {
            reason = "the chunk lies outside a legal state";
            return StateChunkOutcome.Dropped;
        }

        var key = (extensionId: chunk.ExtensionId ?? "", stateId: chunk.StateId ?? "", chunk.ScopePlayerId);
        if (chunk.Offset == 0)
        {
            Discard(key);
            if (_pendingBytes + chunk.TotalLength > MaxPendingBytes)
            {
                reason = $"more than {MaxPendingBytes} bytes of unfinished states";
                return StateChunkOutcome.Dropped;
            }
            _pending[key] = new PendingState(chunk.Revision, new byte[chunk.TotalLength]);
            _pendingBytes += chunk.TotalLength;
        }

        if (!_pending.TryGetValue(key, out var pending) || pending.Revision != chunk.Revision ||
            pending.Buffer.Length != chunk.TotalLength || pending.Received != chunk.Offset)
        {
            Discard(key);
            reason = "the chunk arrived out of sequence";
            return StateChunkOutcome.Dropped;
        }

        Buffer.BlockCopy(chunk.Data!, 0, pending.Buffer, chunk.Offset, chunk.Data!.Length);
        pending.Received += chunk.Data.Length;
        if (pending.Received < pending.Buffer.Length) return StateChunkOutcome.Pending;

        Discard(key);
        completed = new ServerExtensionState
        {
            ExtensionId = key.extensionId,
            StateId = key.stateId,
            ScopePlayerId = chunk.ScopePlayerId,
            Revision = chunk.Revision,
            Removed = false,
            Payload = pending.Buffer,
        };
        return StateChunkOutcome.Completed;
    }

    /// <summary>Forgets an unfinished value, once a newer one of the same state arrived whole.</summary>
    public void Discard(string extensionId, string stateId, int scopePlayerId)
        => Discard((extensionId ?? "", stateId ?? "", scopePlayerId));

    public void Clear()
    {
        _pending.Clear();
        _pendingBytes = 0;
    }

    private void Discard((string, string, int) key)
    {
        if (!_pending.Remove(key, out var pending)) return;
        _pendingBytes -= pending.Buffer.Length;
    }

    private sealed class PendingState
    {
        internal PendingState(ulong revision, byte[] buffer)
        {
            Revision = revision;
            Buffer = buffer;
        }

        internal ulong Revision { get; }
        internal byte[] Buffer { get; }
        internal int Received { get; set; }
    }
}
