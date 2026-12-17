using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CairnMultiplayerMod.Internal.Extensions;

namespace CairnMultiplayer.Api;

/// <summary>A host-owned value automatically replayed to late joiners.</summary>
public sealed class ReplicatedState<T> : IReplicatedStateHandle
{
    private const int GlobalScope = 0;

    private readonly Dictionary<int, T> _playerValues = new();
    private readonly Dictionary<int, ulong> _revisions = new();
    private readonly Action<string> _reportFailure;
    private bool _hasGlobalValue;
    private T _globalValue;

    internal ReplicatedState(string extensionId, string stateId, PayloadCodec<T> codec, Action<string> reportFailure)
    {
        ExtensionId = extensionId;
        StateId = stateId;
        Codec = codec;
        _reportFailure = reportFailure;
        PlayerValues = new ReadOnlyDictionary<int, T>(_playerValues);
    }

    internal string ExtensionId { get; }
    internal string StateId { get; }
    internal PayloadCodec<T> Codec { get; }

    public event Action<ReplicatedStateChange<T>> Changed;

    /// <summary>Every player-scoped value, keyed by CairnMP player id. The global value is not in it.</summary>
    public IReadOnlyDictionary<int, T> PlayerValues { get; }

    public bool TryGet(out T value)
    {
        value = _globalValue;
        return _hasGlobalValue;
    }

    public bool TryGetForPlayer(int playerId, out T value)
        => playerId == GlobalScope ? TryGet(out value) : _playerValues.TryGetValue(playerId, out value);

    /// <summary>The global value, or <paramref name="fallback"/> when the host has not set one.</summary>
    public T Get(T fallback = default) => TryGet(out var value) ? value : fallback;

    /// <summary>The player's value, or <paramref name="fallback"/> when the host has not set one.</summary>
    public T GetForPlayer(int playerId, T fallback = default)
        => TryGetForPlayer(playerId, out var value) ? value : fallback;

    byte[] IReplicatedStateHandle.SerializeObject(object value) => Codec.Serialize((T)value);

    void IReplicatedStateHandle.Validate(byte[] payload, bool removed)
    {
        if (!removed) Codec.Deserialize(payload ?? Array.Empty<byte>());
    }

    void IReplicatedStateHandle.Apply(int scopePlayerId, ulong revision, bool removed, byte[] payload)
    {
        if (_revisions.TryGetValue(scopePlayerId, out var currentRevision) && currentRevision >= revision)
            return;
        _revisions[scopePlayerId] = revision;

        T value = removed ? default : Codec.Deserialize(payload ?? Array.Empty<byte>());
        Store(scopePlayerId, removed, value);
        NotifyChanged(new ReplicatedStateChange<T>(scopePlayerId, revision, removed, value));
    }

    void IReplicatedStateHandle.Reset()
    {
        _hasGlobalValue = false;
        _globalValue = default;
        _playerValues.Clear();
        _revisions.Clear();
    }

    private void Store(int scopePlayerId, bool removed, T value)
    {
        if (scopePlayerId == GlobalScope)
        {
            _hasGlobalValue = !removed;
            _globalValue = value;
        }
        else if (removed)
            _playerValues.Remove(scopePlayerId);
        else
            _playerValues[scopePlayerId] = value;
    }

    private void NotifyChanged(ReplicatedStateChange<T> change)
    {
        if (Changed == null) return;
        foreach (Action<ReplicatedStateChange<T>> subscriber in Changed.GetInvocationList())
        {
            try { subscriber(change); }
            catch (Exception ex) { _reportFailure?.Invoke($"State subscriber failed: {ex}"); }
        }
    }
}
