using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CairnMultiplayer.Api;
using CairnMultiplayer.Shared;

namespace CairnMultiplayerMod.Internal.Extensions;

internal sealed class ExtensionDefinition
{
    internal ExtensionDefinition(ExtensionManifestEntry manifest) => Manifest = manifest;
    internal ExtensionManifestEntry Manifest { get; }
}

internal interface ICommandHandler
{
    /// <summary>
    /// Decodes the request, then runs the handler. Returns false without running it when the
    /// payload does not decode to a request: that is the sender's fault, not the extension's.
    /// </summary>
    bool TryInvoke(MultiplayerPlayer sender, byte[] payload, ExtensionTransaction transaction,
        out string malformedReason);
}

internal sealed class CommandHandler<T> : ICommandHandler
{
    private readonly MultiplayerCommand<T> _command;
    private readonly Action<HostCommandContext<T>> _handler;

    internal CommandHandler(MultiplayerCommand<T> command, Action<HostCommandContext<T>> handler)
    {
        _command = command;
        _handler = handler;
    }

    public bool TryInvoke(MultiplayerPlayer sender, byte[] payload, ExtensionTransaction transaction,
        out string malformedReason)
    {
        T request;
        try { request = _command.Codec.Deserialize(payload); }
        catch (Exception ex)
        {
            malformedReason = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
        if (request is null)
        {
            malformedReason = "the request is null";
            return false;
        }

        malformedReason = "";
        _handler(new HostCommandContext<T>(sender, request, transaction));
        return true;
    }
}

/// <summary>A player's write to their own value in an <see cref="OwnedState{T}"/>.</summary>
internal sealed class OwnedStateWrite<T>
{
    private const byte SetTag = 0;
    private const byte RemoveTag = 1;

    internal OwnedStateWrite(bool removed, T value)
    {
        Removed = removed;
        Value = value;
    }

    internal bool Removed { get; }
    internal T Value { get; }

    /// <summary>One tag byte, then the value in the state's own codec when it is set.</summary>
    internal static PayloadCodec<OwnedStateWrite<T>> CodecOver(PayloadCodec<T> codec) => new(
        write => write.Removed ? new[] { RemoveTag } : Tagged(codec.Serialize(RequireValue(write.Value))),
        bytes => Read(bytes, codec));

    private static T RequireValue(T value)
        => value is null ? throw new ArgumentNullException(nameof(value), "Use RemoveMine to clear a value.") : value;

    private static byte[] Tagged(byte[] payload)
    {
        payload ??= Array.Empty<byte>();
        var tagged = new byte[payload.Length + 1];
        tagged[0] = SetTag;
        Buffer.BlockCopy(payload, 0, tagged, 1, payload.Length);
        return tagged;
    }

    private static OwnedStateWrite<T> Read(byte[] bytes, PayloadCodec<T> codec)
    {
        if (bytes is [RemoveTag]) return new OwnedStateWrite<T>(removed: true, default);
        if (bytes is not [SetTag, ..]) throw new FormatException("not a write to an owned value");
        T value = codec.Deserialize(bytes[1..]);
        if (value is null) throw new FormatException("the value is null");
        return new OwnedStateWrite<T>(removed: false, value);
    }
}

internal interface IReplicatedStateHandle
{
    byte[] SerializeObject(object value);
    void Validate(byte[] payload, bool removed);
    void Apply(int scopePlayerId, ulong revision, bool removed, byte[] payload);
    void Reset();
}

internal interface IMultiplayerEventHandle
{
    byte[] SerializeObject(object value);
    void Validate(byte[] payload);
    void Apply(int sourcePlayerId, byte[] payload);
}

internal interface IMultiplayerStreamHandle
{
    /// <summary>
    /// Decodes a payload from another player and hands it to the subscribers. Returns false
    /// when it does not decode: the sender's fault, so it is logged but never held against
    /// the extension.
    /// </summary>
    bool Deliver(int sourcePlayerId, byte[] payload);
}

internal sealed class ExtensionTransaction
{
    private static ulong _nextRevision = 1;

    internal ExtensionTransaction(string extensionId, int sourcePlayerId)
    {
        ExtensionId = extensionId;
        SourcePlayerId = sourcePlayerId;
    }

    internal string ExtensionId { get; }
    internal int SourcePlayerId { get; }
    internal bool IsRejected { get; private set; }
    internal string RejectionReason { get; private set; } = "";
    internal List<StagedState> States { get; } = new();
    internal List<StagedEvent> Events { get; } = new();
    internal List<Action> AfterCommitEffects { get; } = new();

    internal void StageState<T>(ReplicatedState<T> state, int scopePlayerId, bool removed, T value)
    {
        EnsureOwned(state?.ExtensionId);
        byte[] payload = removed ? Array.Empty<byte>() : state.Codec.Serialize(value) ?? Array.Empty<byte>();
        EnsureSize(payload, Protocol.MaxExtensionStateBytes);
        States.Add(new StagedState(state.StateId, state, scopePlayerId, _nextRevision++, removed, payload));
    }

    /// <summary>Stages an event for every player, or only for <paramref name="recipients"/> when given.</summary>
    internal void StageEvent<T>(MultiplayerEvent<T> multiplayerEvent, T value, IEnumerable<int> recipients = null)
    {
        EnsureOwned(multiplayerEvent?.ExtensionId);
        byte[] payload = multiplayerEvent.Codec.Serialize(value) ?? Array.Empty<byte>();
        EnsureSize(payload, Protocol.MaxExtensionPayloadBytes);
        Events.Add(new StagedEvent(multiplayerEvent.EventId, multiplayerEvent, payload, recipients?.Distinct().ToArray()));
    }

    internal void Reject(string reason)
    {
        IsRejected = true;
        RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Rejected by extension." : reason;
        States.Clear();
        Events.Clear();
        AfterCommitEffects.Clear();
    }

    internal void StageAfterCommit(Action effect)
    {
        if (effect == null) throw new ArgumentNullException(nameof(effect));
        AfterCommitEffects.Add(effect);
    }

    private void EnsureOwned(string ownerId)
    {
        if (!string.Equals(ownerId, ExtensionId, StringComparison.Ordinal))
            throw new InvalidOperationException("A command may only mutate contracts owned by its extension.");
    }

    private static void EnsureSize(byte[] payload, int maxBytes)
    {
        if (payload.Length > maxBytes)
            throw new InvalidOperationException($"Managed effect of {payload.Length} bytes exceeds {maxBytes} bytes.");
    }
}

internal readonly struct StagedState
{
    internal StagedState(string stateId, IReplicatedStateHandle handle, int scopePlayerId,
        ulong revision, bool removed, byte[] payload)
    {
        StateId = stateId;
        Handle = handle;
        ScopePlayerId = scopePlayerId;
        Revision = revision;
        Removed = removed;
        Payload = payload;
    }
    internal string StateId { get; }
    internal IReplicatedStateHandle Handle { get; }
    internal int ScopePlayerId { get; }
    internal ulong Revision { get; }
    internal bool Removed { get; }
    internal byte[] Payload { get; }
}

internal readonly struct StagedEvent
{
    internal StagedEvent(string eventId, IMultiplayerEventHandle handle, byte[] payload, int[] recipients)
    {
        EventId = eventId;
        Handle = handle;
        Payload = payload;
        Recipients = recipients;
    }
    internal string EventId { get; }
    internal IMultiplayerEventHandle Handle { get; }
    internal byte[] Payload { get; }
    /// <summary>The players to reach, or null for every player with the extension.</summary>
    internal int[] Recipients { get; }
}

internal readonly struct PendingCommand
{
    internal PendingCommand(TaskCompletionSource<CommandResult> completion, DateTime deadline)
    {
        Completion = completion;
        Deadline = deadline;
    }
    internal TaskCompletionSource<CommandResult> Completion { get; }
    internal DateTime Deadline { get; }
}

internal readonly struct RateWindow
{
    internal RateWindow(DateTime start, int count)
    {
        Start = start;
        Count = count;
    }
    internal DateTime Start { get; }
    internal int Count { get; }
}
