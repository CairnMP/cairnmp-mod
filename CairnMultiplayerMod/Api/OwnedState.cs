using System;
using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Extensions;

namespace CairnMultiplayer.Api;

/// <summary>
/// A value each player sets for themselves, such as a status or a loadout. The host checks
/// every write and stores it under the sender's id only, so no player can write another's.
/// Late joiners receive every value, and a player's value is removed when they leave.
/// </summary>
public sealed class OwnedState<T>
{
    private readonly ExtensionRuntime _runtime;
    private readonly ReplicatedState<T> _state;
    private readonly MultiplayerCommand<OwnedStateWrite<T>> _write;

    internal OwnedState(ExtensionRuntime runtime, ReplicatedState<T> state,
        MultiplayerCommand<OwnedStateWrite<T>> write)
    {
        _runtime = runtime;
        _state = state;
        _write = write;
    }

    /// <summary>A player's value changed. <c>ScopePlayerId</c> is that player.</summary>
    public event Action<ReplicatedStateChange<T>> Changed
    {
        add => _state.Changed += value;
        remove => _state.Changed -= value;
    }

    /// <summary>Every player's value, keyed by CairnMP player id.</summary>
    public IReadOnlyDictionary<int, T> PlayerValues => _state.PlayerValues;

    public bool TryGetForPlayer(int playerId, out T value) => _state.TryGetForPlayer(playerId, out value);

    /// <summary>The player's value, or <paramref name="fallback"/> when they have not set one.</summary>
    public T GetForPlayer(int playerId, T fallback = default) => _state.GetForPlayer(playerId, fallback);

    /// <summary>
    /// Asks the host to store <paramref name="value"/> as the local player's value.
    /// <paramref name="onResult"/> receives the host's answer on the game thread; without it, a
    /// refusal is logged. Never throws.
    /// </summary>
    public void SetMine(T value, Action<CommandResult> onResult = null)
        => _runtime.SendCommand(_write, new OwnedStateWrite<T>(removed: false, value), onResult);

    /// <summary>Asks the host to clear the local player's value. Never throws.</summary>
    public void RemoveMine(Action<CommandResult> onResult = null)
        => _runtime.SendCommand(_write, new OwnedStateWrite<T>(removed: true, default), onResult);
}
