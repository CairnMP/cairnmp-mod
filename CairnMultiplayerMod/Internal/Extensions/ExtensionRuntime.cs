using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CairnMultiplayer.Api;
using CairnMultiplayer.Shared;
using CairnMultiplayer.Shared.Extensions;
using CairnMultiplayerMod.Internal.Networking.Authoritative;

namespace CairnMultiplayerMod.Internal.Extensions;

internal interface IExtensionNetworkBridge
{
    bool IsConnected { get; }
    /// <summary>The local player has been admitted: the host now routes their commands.</summary>
    bool IsSessionReady { get; }
    bool IsHost { get; }
    int LocalPlayerId { get; }
    MultiplayerPlayer LocalPlayer { get; }
    IReadOnlyList<MultiplayerPlayer> Players { get; }
    bool TryGetPlayer(int playerId, out MultiplayerPlayer player);
    bool TryGetPresence(int playerId, out PlayerPresence presence);
    /// <summary>The body root of a remote player's last frame, and the facing they last sent.</summary>
    bool TryGetSentPose(int playerId, out Vector3 position, out float yawDegrees);
    bool TryGetLobby(out LobbyInfo lobby);
    /// <summary>Host only: asks a remote player's game to move their climber.</summary>
    bool SendTeleport(int playerId, Vector3 position, float yawDegrees);
    bool IsExtensionEnabled(string extensionId, int playerId);
    /// <summary>Clients are still far behind on this extension's earlier traffic.</summary>
    bool IsBacklogged(string extensionId);
    void SendCommand(ClientExtensionCommand command);
    void BroadcastEvent(ServerExtensionEvent multiplayerEvent, string extensionId);
    /// <summary>To one remote player, when the host admitted them with the extension.</summary>
    void SendEvent(ServerExtensionEvent multiplayerEvent, string extensionId, int playerId);
    void BroadcastState(ServerExtensionState state, string extensionId);
    /// <summary>To the host from a client; from the host, to every player with the extension.</summary>
    void SendStream(string extensionId, string streamId, byte[] payload);
    void ReportExtensionFailure(string extensionId, string message);
}

/// <summary>What the public API reads from the game and asks of it. Game thread only.</summary>
internal interface IExtensionGameBridge
{
    /// <summary>The local climber's body root and facing.</summary>
    bool TryGetLocalPose(out Vector3 position, out float yawDegrees);
    /// <summary>A remote climber's body root, when this game draws it.</summary>
    bool TryGetRemoteBodyPosition(int playerId, out Vector3 position);
    bool IsLobbyPanelOpen { get; }
    bool TryOpenLobbyPanel();
    void AddChatLine(string text);
    /// <summary>Adds a "/name" chat command. Throws when CairnMP or another mod has the name.</summary>
    IDisposable AddChatCommand(string name, string usage, string description, Action<string> run);
    void ShowHudMessage(string id, string text, float seconds);
    void HideHudMessage(string id);
    /// <summary>Moves the local climber, when their game allows it.</summary>
    bool TryTeleportLocalPlayer(Vector3 position, float yawDegrees);
}

internal sealed class ExtensionRuntime
{
    /// <summary>A mod writes one line at a time in the chat and the HUD, as CairnMP does.</summary>
    internal const int MaxChatLineLength = 200;
    private const int MaxHudMessageLength = 120;
    private const int MaxChatCommandNameLength = 32;
    private const int MaxChatCommandUsageLength = 64;
    private const int MaxChatCommandDescriptionLength = 120;

    /// <summary>Bounds the host's memory and the replay a late joiner waits for.</summary>
    internal const int MaxStateBytesPerExtension = 4 * 1024 * 1024;
    private const int StreamPacketsPerSecond = 60;
    private const int StreamBurstPackets = 30;
    private const int MaxCommandsPerWindow = 120;
    private static readonly TimeSpan CommandRateWindow = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(10);
    private const int CircuitBreakerFailureThreshold = 3;
    private const string ReservedIdPrefix = "cairnmp";
    // ':' is outside the contract id alphabet, so no command a mod registers can take this id.
    private const string OwnedStateCommandPrefix = "owned:";
    private const string BackloggedReason = "Players are still receiving this mod's earlier updates. Try again shortly.";

    private readonly Dictionary<string, ExtensionDefinition> _extensions = new(StringComparer.Ordinal);
    private readonly Dictionary<(string extensionId, string commandId), ICommandHandler> _commands = new();
    private readonly Dictionary<(string extensionId, string stateId), IReplicatedStateHandle> _states = new();
    private readonly Dictionary<(string extensionId, string eventId), IMultiplayerEventHandle> _events = new();
    private readonly Dictionary<(string extensionId, string streamId), (IMultiplayerStreamHandle handle, PeerBudget budget)> _streams = new();
    private readonly ExtensionStateAssembler _stateAssembler = new();
    private readonly ConcurrentDictionary<uint, PendingCommand> _pendingCommands = new();
    private readonly Dictionary<(string extensionId, string stateId, int scopePlayerId), ServerExtensionState> _officialStates = new();
    private readonly Dictionary<(int playerId, string extensionId, string commandId), RateWindow> _commandRates = new();
    private readonly Dictionary<string, int> _extensionFailures = new(StringComparer.Ordinal);
    private readonly HashSet<string> _disabledExtensions = new(StringComparer.Ordinal);
    // Extensions shipped inside the mod itself (see Framework/). The rate limit and the
    // circuit breaker exist to contain third-party code; applied to our own features they
    // would throttle legitimate traffic and switch off part of the game after a hiccup.
    private readonly HashSet<string> _privilegedExtensions = new(StringComparer.Ordinal);
    private IExtensionNetworkBridge _bridge;
    private IExtensionGameBridge _game;
    private readonly List<ContextHold> _contextHolds = new();
    private readonly Dictionary<int, PlayerPresence> _reportedPresences = new();
    private int _nextRequestId;
    private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
    private readonly ConcurrentQueue<Func<bool>> _completionCallbacks = new();

    // Poll tasks from the game loop, rather than scheduling game code on the thread pool.
    internal void ObserveCompletion<T>(Task<T> task, Action<Task<T>> handler)
    {
        if (IsOnGameThread && task.IsCompleted)
        {
            handler(task);
            return;
        }
        _completionCallbacks.Enqueue(() =>
        {
            if (!task.IsCompleted) return false;
            handler(task);
            return true;
        });
    }

    private void DrainCompletionCallbacks()
    {
        if (!IsOnGameThread)
            throw new InvalidOperationException("Extension callbacks must be pumped on the game thread.");
        var count = _completionCallbacks.Count;
        for (int i = 0; i < count && _completionCallbacks.TryDequeue(out var callback); i++)
        {
            try { if (!callback()) _completionCallbacks.Enqueue(callback); }
            catch (Exception ex) { _bridge?.ReportExtensionFailure("cairnmp.api", $"Completion callback failed: {ex.Message}"); }
        }
    }

    internal bool IsConnected => _bridge?.IsConnected == true;
    internal bool IsSessionReady => _bridge?.IsSessionReady == true;
    internal bool IsHost => _bridge?.IsHost == true;
    internal int LocalPlayerId => _bridge?.LocalPlayerId ?? default;
    internal MultiplayerPlayer LocalPlayer => _bridge?.LocalPlayer ?? default;
    internal IReadOnlyList<MultiplayerPlayer> Players => _bridge?.Players ?? Array.Empty<MultiplayerPlayer>();

    internal bool TryGetPlayer(int playerId, out MultiplayerPlayer player)
    {
        player = default;
        return _bridge?.TryGetPlayer(playerId, out player) == true;
    }

    internal bool TryGetPresence(int playerId, out PlayerPresence presence)
    {
        presence = default;
        return _bridge?.TryGetPresence(playerId, out presence) == true;
    }

    internal bool TryGetPlayerPose(int playerId, out PlayerPose pose)
    {
        pose = default;
        if (!IsOnGameThread || _game == null || !TryGetPlayer(playerId, out var player) ||
            !TryGetPresence(playerId, out var presence) || presence.Activity != PlayerActivity.InGame)
            return false;
        if (player.IsLocal)
        {
            if (!_game.TryGetLocalPose(out var position, out var yaw)) return false;
            pose = new PlayerPose(playerId, position, yaw, fromBody: true);
            return true;
        }

        if (!_bridge.TryGetSentPose(playerId, out var sent, out var sentYaw)) return false;
        bool fromBody = _game.TryGetRemoteBodyPosition(playerId, out var body);
        pose = new PlayerPose(playerId, fromBody ? body : sent, sentYaw, fromBody);
        return true;
    }

    internal bool TryGetLobby(out LobbyInfo lobby)
    {
        lobby = default;
        return _bridge?.TryGetLobby(out lobby) == true;
    }

    internal bool IsLobbyPanelOpen => IsOnGameThread && _game?.IsLobbyPanelOpen == true;

    internal bool TryOpenLobbyPanel() => IsOnGameThread && _game?.TryOpenLobbyPanel() == true;

    private bool IsOnGameThread => Environment.CurrentManagedThreadId == _mainThreadId;

    /// <summary>
    /// What the held contexts leave on, read where CairnMP decides each function. The circuit
    /// breaker only stops a mod's traffic: its activity, and the contexts it holds, go on.
    /// </summary>
    internal SessionContext Context { get; private set; } = SessionContext.Everything;

    internal IDisposable RequestContext(MultiplayerExtension extension, SessionContext context)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        if (context == null) throw new ArgumentNullException(nameof(context));
        RequireGameThread();
        var hold = new ContextHold(this, context);
        _contextHolds.Add(hold);
        RecomputeContext();
        return hold;
    }

    private void ReleaseContext(ContextHold hold)
    {
        RequireGameThread();
        if (_contextHolds.Remove(hold)) RecomputeContext();
    }

    private void RecomputeContext()
        => Context = SessionContext.Combine(_contextHolds.Select(hold => hold.Context));

    private sealed class ContextHold : IDisposable
    {
        private ExtensionRuntime _runtime;

        internal ContextHold(ExtensionRuntime runtime, SessionContext context)
        {
            _runtime = runtime;
            Context = context;
        }

        internal SessionContext Context { get; }

        public void Dispose()
        {
            var runtime = _runtime;
            if (runtime == null) return;
            runtime.ReleaseContext(this);
            _runtime = null;
        }
    }

    private void RequireGameThread()
    {
        if (!IsOnGameThread) throw new InvalidOperationException("Call this on the game thread.");
    }

    internal void AddChatLine(MultiplayerExtension extension, string text)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        RequireGameThread();
        var line = ScreenText.ToLine(text, MaxChatLineLength);
        if (line.Length > 0) _game?.AddChatLine(line);
    }

    internal IDisposable RegisterChatCommand(MultiplayerExtension extension, string name, string usage,
        string description, Action<string> run)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        if (run == null) throw new ArgumentNullException(nameof(run));
        RequireGameThread();
        name = (name ?? "").TrimStart('/').ToLowerInvariant();
        if (!IsChatCommandName(name))
            throw new ArgumentException(
                $"The chat command name '{name}' is invalid: use 1-{MaxChatCommandNameLength} ASCII letters, digits, '-' or '_'.",
                nameof(name));
        if (_game == null)
            throw new InvalidOperationException(
                "CairnMP has not started yet: register chat commands from OnLateInitializeMelon or later.");

        usage = ScreenText.ToLine(usage, MaxChatCommandUsageLength);
        var extensionId = extension.Id;
        return _game.AddChatCommand(name, usage.Length > 0 ? usage : "/" + name,
            ScreenText.ToLine(description, MaxChatCommandDescriptionLength),
            args => RunChatCommand(extensionId, name, run, args));
    }

    private void RunChatCommand(string extensionId, string name, Action<string> run, string args)
    {
        try
        {
            run(args ?? "");
        }
        catch (Exception ex)
        {
            _bridge?.ReportExtensionFailure(extensionId, $"/{name} failed: {ex}");
            _game?.AddChatLine($"/{name} failed.");
        }
    }

    private static bool IsChatCommandName(string name)
    {
        if (name.Length == 0 || name.Length > MaxChatCommandNameLength) return false;
        foreach (char c in name)
        {
            if ((c < 'a' || c > 'z') && (c < '0' || c > '9') && c != '-' && c != '_') return false;
        }
        return true;
    }

    internal void ShowMessage(MultiplayerExtension extension, string messageId, string text, float seconds)
    {
        ValidateContract(extension, "message", messageId);
        if (!float.IsFinite(seconds) || seconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(seconds), "A message stays a finite number of seconds above zero.");
        var line = ScreenText.ToLine(text, MaxHudMessageLength);
        if (line.Length == 0) throw new ArgumentException("The message has no text to show.", nameof(text));
        RequireGameThread();
        _game?.ShowHudMessage(HudMessageId(extension, messageId), line, seconds);
    }

    internal void HideMessage(MultiplayerExtension extension, string messageId)
    {
        ValidateContract(extension, "message", messageId);
        RequireGameThread();
        _game?.HideHudMessage(HudMessageId(extension, messageId));
    }

    // ':' is outside the id alphabet, so no id of CairnMP's or of another mod can match.
    private static string HudMessageId(MultiplayerExtension extension, string messageId)
        => extension.Id + ":" + messageId;

    /// <summary>
    /// Host only. Moves a player in game: the host's own climber at once, anyone else's
    /// through the request /bring sends. False when nothing was moved or sent.
    /// </summary>
    internal bool TeleportPlayer(MultiplayerExtension extension, int playerId, Vector3 position, float yawDegrees)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        if (!IsOnGameThread || _game == null || !IsHost || _disabledExtensions.Contains(extension.Id))
            return false;
        // A position can come from a player's request: a bad one is refused, never thrown, so
        // it cannot count toward switching the mod off.
        if (!PacketValidation.IsValidPose(position.X, position.Y, position.Z, yawDegrees) ||
            !TryGetPlayer(playerId, out var player) ||
            !TryGetPresence(playerId, out var presence) || presence.Activity != PlayerActivity.InGame)
            return false;

        return player.IsLocal
            ? _game.TryTeleportLocalPlayer(position, yawDegrees)
            : _bridge.SendTeleport(playerId, position, yawDegrees);
    }

    internal event Action SessionReady;
    internal event Action SessionEnded;
    internal event Action<MultiplayerPlayer> PlayerJoined;
    internal event Action<MultiplayerPlayer> PlayerLeft;
    internal event Action<PlayerPresence> PlayerPresenceChanged;
    internal event Action<string, string> ExtensionDisabled;

    internal MultiplayerExtension Register(ExtensionRegistration registration)
        => RegisterCore(registration, allowReservedId: false);

    private MultiplayerExtension RegisterCore(ExtensionRegistration registration, bool allowReservedId)
    {
        if (registration == null) throw new ArgumentNullException(nameof(registration));
        if (!ExtensionNegotiator.IsValidExtensionId(registration.Id))
            throw new ArgumentException(
                $"Extension id '{registration.Id}' is invalid: use 3-64 lowercase ASCII characters, starting with a letter or a digit, then letters, digits, '.', '-' or '_'.",
                nameof(registration));
        if (!allowReservedId && IsReservedId(registration.Id))
            throw new ArgumentException(
                $"Extension id '{registration.Id}' is reserved for CairnMP itself. Use a reverse-domain id you own, such as 'com.yourname.yourmod'.",
                nameof(registration));
        if (registration.Version == null)
            throw new ArgumentException("Extension version is required.", nameof(registration));
        if (registration.DisplayName?.Length > Protocol.MaxExtensionDisplayNameLength)
            throw new ArgumentException(
                $"The display name of extension '{registration.Id}' is longer than {Protocol.MaxExtensionDisplayNameLength} characters.",
                nameof(registration));
        if (registration.MinimumPeerVersion != null && registration.MaximumPeerVersion != null &&
            registration.MinimumPeerVersion > registration.MaximumPeerVersion)
            throw new ArgumentException("MinimumPeerVersion cannot be greater than MaximumPeerVersion.", nameof(registration));
        if (IsConnected)
            throw new InvalidOperationException("Extensions must be registered before joining or hosting a lobby.");
        if (_extensions.ContainsKey(registration.Id))
            throw new InvalidOperationException(
                $"Extension '{registration.Id}' is already registered. Each mod needs its own id: if you started from an example, rename its id.");

        var definition = new ExtensionDefinition(new ExtensionManifestEntry
        {
            Id = registration.Id,
            Version = registration.Version.ToString(),
            MinimumPeerVersion = registration.MinimumPeerVersion?.ToString() ?? "",
            MaximumPeerVersion = registration.MaximumPeerVersion?.ToString() ?? "",
            Required = registration.Requirement == ExtensionRequirement.Required,
            DisplayName = registration.DisplayName ?? "",
        });
        _extensions.Add(registration.Id, definition);
        return new MultiplayerExtension(this, definition);
    }

    /// <summary>
    /// Registers an extension that ships with the mod, exempt from the third-party
    /// safeguards: no command rate limit (a feature may legitimately talk every frame) and
    /// no circuit breaker (a transient failure must not switch a feature off mid-session).
    /// Failures are still reported, so they stay visible in the logs.
    /// </summary>
    internal MultiplayerExtension RegisterPrivileged(ExtensionRegistration registration)
    {
        var extension = RegisterCore(registration, allowReservedId: true);
        _privilegedExtensions.Add(extension.Id);
        return extension;
    }

    internal bool IsPrivileged(string extensionId)
        => extensionId != null && _privilegedExtensions.Contains(extensionId);

    // "cairnmp" itself, and "cairnmp" followed by a separator: "cairnmp.core", "cairnmp-x"...
    private static bool IsReservedId(string id)
        => id.StartsWith(ReservedIdPrefix, StringComparison.Ordinal) &&
           (id.Length == ReservedIdPrefix.Length || !char.IsLetterOrDigit(id[ReservedIdPrefix.Length]));

    internal MultiplayerCommand<T> RegisterCommand<T>(MultiplayerExtension extension, string commandId,
        Action<HostCommandContext<T>> handler, PayloadCodec<T> codec)
    {
        ValidateContract(extension, "command", commandId, handler, codec);
        var key = (extension.Id, commandId);
        if (_commands.ContainsKey(key)) throw DuplicateContract("command", extension.Id, commandId);
        var command = new MultiplayerCommand<T>(this, extension.Id, commandId, codec);
        _commands.Add(key, new CommandHandler<T>(command, handler));
        return command;
    }

    internal ReplicatedState<T> RegisterState<T>(MultiplayerExtension extension, string stateId, PayloadCodec<T> codec)
    {
        ValidateContract(extension, "state", stateId, codec);
        var key = (extension.Id, stateId);
        if (_states.ContainsKey(key)) throw DuplicateContract("state", extension.Id, stateId);
        var state = new ReplicatedState<T>(extension.Id, stateId, codec,
            message => _bridge?.ReportExtensionFailure(extension.Id, message));
        _states.Add(key, state);
        return state;
    }

    internal OwnedState<T> RegisterOwnedState<T>(MultiplayerExtension extension, string stateId,
        Func<MultiplayerPlayer, T, string> validate, PayloadCodec<T> codec)
    {
        var state = RegisterState(extension, stateId, codec);
        string commandId = OwnedStateCommandPrefix + stateId;
        var write = new MultiplayerCommand<OwnedStateWrite<T>>(this, extension.Id, commandId,
            OwnedStateWrite<T>.CodecOver(codec));
        _commands.Add((extension.Id, commandId), new CommandHandler<OwnedStateWrite<T>>(write,
            context => ApplyOwnedWrite(context, state, validate)));
        return new OwnedState<T>(this, state, write);
    }

    // The value is stored under the sender's id only: a player can never write another's.
    private void ApplyOwnedWrite<T>(HostCommandContext<OwnedStateWrite<T>> context,
        ReplicatedState<T> state, Func<MultiplayerPlayer, T, string> validate)
    {
        // An unknown sender has id 0, the global scope, which no player may write.
        if (context.Sender.Id == 0)
        {
            context.Reject("The sender is not in the session.");
            return;
        }

        var write = context.Request;
        if (write.Removed)
        {
            context.RemoveForPlayer(state, context.Sender.Id);
            return;
        }

        string refusal;
        try
        {
            refusal = validate?.Invoke(context.Sender, write.Value);
        }
        catch (Exception ex)
        {
            // Any player can send any value: one the check cannot read is refused like a
            // malformed request, without counting toward the circuit breaker.
            _bridge?.ReportExtensionFailure(state.ExtensionId,
                $"The check of owned state '{state.StateId}' failed on a write from player {context.Sender.Id}: {ex}");
            refusal = "The host could not check this value.";
        }
        if (refusal != null)
        {
            context.Reject(refusal);
            return;
        }
        context.SetForPlayer(state, context.Sender.Id, write.Value);
    }

    internal MultiplayerEvent<T> RegisterEvent<T>(MultiplayerExtension extension, string eventId, PayloadCodec<T> codec)
    {
        ValidateContract(extension, "event", eventId, codec);
        var key = (extension.Id, eventId);
        if (_events.ContainsKey(key)) throw DuplicateContract("event", extension.Id, eventId);
        var multiplayerEvent = new MultiplayerEvent<T>(extension.Id, eventId, codec,
            message => _bridge?.ReportExtensionFailure(extension.Id, message));
        _events.Add(key, multiplayerEvent);
        return multiplayerEvent;
    }

    internal MultiplayerStream<T> RegisterStream<T>(MultiplayerExtension extension, string streamId, PayloadCodec<T> codec)
    {
        ValidateContract(extension, "stream", streamId, codec);
        var key = (extension.Id, streamId);
        if (_streams.ContainsKey(key)) throw DuplicateContract("stream", extension.Id, streamId);
        var stream = new MultiplayerStream<T>(this, extension.Id, streamId, codec,
            message => _bridge?.ReportExtensionFailure(extension.Id, message));
        _streams.Add(key, (stream, new PeerBudget(StreamBurstPackets, StreamPacketsPerSecond)));
        return stream;
    }

    /// <summary>Sends a stream payload. Returns false, without throwing, when it cannot leave.</summary>
    internal bool SendStream<T>(MultiplayerStream<T> stream, T value)
    {
        if (!IsSessionReady || _disabledExtensions.Contains(stream.ExtensionId) ||
            !IsExtensionEnabled(stream.ExtensionId, LocalPlayerId))
            return false;

        byte[] payload;
        try { payload = stream.Codec.Serialize(value) ?? Array.Empty<byte>(); }
        catch (Exception ex)
        {
            stream.ReportFailure($"Could not serialize a payload: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        if (payload.Length > Protocol.MaxExtensionStreamPayloadBytes)
        {
            stream.ReportFailure(
                $"Dropped a {payload.Length}-byte payload: a stream payload is limited to {Protocol.MaxExtensionStreamPayloadBytes} bytes.");
            return false;
        }

        _bridge.SendStream(stream.ExtensionId, stream.StreamId, payload);
        return true;
    }

    /// <summary>
    /// Checks a client's stream payload and hands it to the host's own subscribers. Returns
    /// whether the host should relay it to the other players.
    /// </summary>
    internal bool AcceptClientStream(int sourcePlayerId, ClientExtensionStream packet)
    {
        if (!IsHost || !_streams.TryGetValue((packet.ExtensionId ?? "", packet.StreamId ?? ""), out var stream))
            return false;
        if (_disabledExtensions.Contains(packet.ExtensionId) || !IsExtensionEnabled(packet.ExtensionId, sourcePlayerId))
            return false;
        if (!stream.budget.Take(sourcePlayerId)) return false;
        return stream.handle.Deliver(sourcePlayerId, packet.Payload ?? Array.Empty<byte>());
    }

    internal void ApplyStream(ServerExtensionStream packet)
    {
        if (_disabledExtensions.Contains(packet.ExtensionId ?? "")) return;
        if (!_streams.TryGetValue((packet.ExtensionId ?? "", packet.StreamId ?? ""), out var stream)) return;
        stream.handle.Deliver(packet.FromPlayerId, packet.Payload ?? Array.Empty<byte>());
    }

    internal Task<CommandResult> SendCommandAsync<T>(MultiplayerCommand<T> command, T request,
        CancellationToken cancellationToken)
    {
        if (!IsConnected)
            return Task.FromResult(new CommandResult(0, CommandStatus.Unavailable, "Not connected to a CairnMP session."));
        // Until the host admits this player it drops their commands: answer now rather than
        // let the caller wait for the timeout.
        if (!IsSessionReady)
            return Task.FromResult(new CommandResult(0, CommandStatus.Unavailable, "The session is not ready yet."));

        byte[] payload;
        try { payload = command.Codec.Serialize(request) ?? Array.Empty<byte>(); }
        catch (Exception ex)
        {
            return Task.FromResult(new CommandResult(0, CommandStatus.Failed,
                $"Could not serialize command: {ex.Message}"));
        }
        if (payload.Length > Protocol.MaxExtensionPayloadBytes)
            return Task.FromResult(new CommandResult(0, CommandStatus.Rejected,
                $"Command payload exceeds {Protocol.MaxExtensionPayloadBytes} bytes."));

        uint requestId = NextRequestId();
        var packet = new ClientExtensionCommand
        {
            RequestId = requestId,
            ExtensionId = command.ExtensionId,
            CommandId = command.CommandId,
            Payload = payload,
        };

        if (IsHost)
            return Task.FromResult(ExecuteHostCommand(LocalPlayer.Id, packet));

        // Network results and timeouts complete from NetworkManager.Update on Unity's main thread.
        var completion = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingCommands.TryAdd(requestId, new PendingCommand(completion, DateTime.UtcNow + DefaultCommandTimeout));
        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() =>
            {
                if (_pendingCommands.TryRemove(requestId, out _))
                    completion.TrySetCanceled(cancellationToken);
            });
        }
        _bridge.SendCommand(packet);
        return completion.Task;
    }

    /// <summary>
    /// Sends a command and hands its result to <paramref name="onResult"/> on the game thread.
    /// Never throws. Without a callback, a command that does not commit is logged instead.
    /// </summary>
    internal void SendCommand<T>(MultiplayerCommand<T> command, T request, Action<CommandResult> onResult)
    {
        Task<CommandResult> pending;
        try { pending = SendCommandAsync(command, request, CancellationToken.None); }
        catch (Exception ex)
        {
            pending = Task.FromResult(new CommandResult(0, CommandStatus.Failed, $"Could not send command: {ex.Message}"));
        }
        ObserveCompletion(pending, task => DeliverCommandResult(command, task.Result, onResult));
    }

    private void DeliverCommandResult<T>(MultiplayerCommand<T> command, CommandResult result,
        Action<CommandResult> onResult)
    {
        if (onResult == null)
        {
            if (!result.Committed)
                _bridge?.ReportExtensionFailure(command.ExtensionId,
                    $"Command '{command.CommandId}' not committed ({result.Status}): {result.Reason}");
            return;
        }

        try { onResult(result); }
        catch (Exception ex)
        {
            _bridge?.ReportExtensionFailure(command.ExtensionId,
                $"Result callback of command '{command.CommandId}' failed: {ex}");
        }
    }

    internal CommandResult ExecuteHostCommand(int sourcePlayerId, ClientExtensionCommand packet)
    {
        if (!IsHost)
            return new CommandResult(packet.RequestId, CommandStatus.Unavailable, "This peer is not the host.");
        if (_disabledExtensions.Contains(packet.ExtensionId ?? ""))
            return new CommandResult(packet.RequestId, CommandStatus.Unavailable,
                "Extension was disabled for this session after repeated failures.");
        if (!_commands.TryGetValue((packet.ExtensionId ?? "", packet.CommandId ?? ""), out var handler))
            return new CommandResult(packet.RequestId, CommandStatus.Rejected, "Unknown extension command.");
        if (!IsExtensionEnabled(packet.ExtensionId, sourcePlayerId))
            return new CommandResult(packet.RequestId, CommandStatus.Rejected, "Extension is not enabled for this player.");
        if (_bridge.IsBacklogged(packet.ExtensionId))
            return new CommandResult(packet.RequestId, CommandStatus.Unavailable, BackloggedReason);
        if ((packet.Payload?.Length ?? 0) > Protocol.MaxExtensionPayloadBytes)
            return new CommandResult(packet.RequestId, CommandStatus.Rejected, "Command payload is too large.");
        if (!ConsumeCommandBudget(sourcePlayerId, packet.ExtensionId, packet.CommandId))
            return new CommandResult(packet.RequestId, CommandStatus.Rejected, "Extension command rate limit exceeded.");

        var transaction = new ExtensionTransaction(packet.ExtensionId, sourcePlayerId);
        try
        {
            if (!handler.TryInvoke(FindPlayer(sourcePlayerId), packet.Payload ?? Array.Empty<byte>(), transaction,
                    out var malformedReason))
            {
                // A modified or outdated client can send anything: refusing its request must not
                // count against the extension, or three bad packets would switch it off for everyone.
                _bridge?.ReportExtensionFailure(packet.ExtensionId,
                    $"Rejected a malformed '{packet.CommandId}' request from player {sourcePlayerId}: {malformedReason}");
                return new CommandResult(packet.RequestId, CommandStatus.Rejected, "Malformed request.");
            }
            if (transaction.IsRejected)
                return new CommandResult(packet.RequestId, CommandStatus.Rejected, transaction.RejectionReason);
            if (ExceedsStateBudget(transaction, out var overBudget))
                return RefuseOverBudget(packet.RequestId, transaction.ExtensionId, overBudget);
            bool postCommitFailed = Commit(transaction);
            if (!postCommitFailed)
                _extensionFailures.Remove(packet.ExtensionId);
            return new CommandResult(packet.RequestId, CommandStatus.Committed, "");
        }
        catch (Exception ex)
        {
            RecordFailure(packet.ExtensionId, ex);
            return new CommandResult(packet.RequestId, CommandStatus.Failed,
                $"Extension handler failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal CommandResult CommitHostEffects(MultiplayerExtension extension, Action<AuthoritativeContext> buildEffects)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        if (buildEffects == null) throw new ArgumentNullException(nameof(buildEffects));
        if (!IsHost)
            return new CommandResult(0, CommandStatus.Unavailable, "Only the authoritative host may commit state.");
        if (_disabledExtensions.Contains(extension.Id))
            return new CommandResult(0, CommandStatus.Unavailable,
                "Extension was disabled for this session after repeated failures.");
        if (_bridge.IsBacklogged(extension.Id))
            return new CommandResult(0, CommandStatus.Unavailable, BackloggedReason);

        var transaction = new ExtensionTransaction(extension.Id, LocalPlayer.Id);
        try
        {
            buildEffects(new AuthoritativeContext(transaction));
            if (transaction.IsRejected)
                return new CommandResult(0, CommandStatus.Rejected, transaction.RejectionReason);
            if (ExceedsStateBudget(transaction, out var overBudget))
                return RefuseOverBudget(0, transaction.ExtensionId, overBudget);
            bool postCommitFailed = Commit(transaction);
            if (!postCommitFailed) _extensionFailures.Remove(extension.Id);
            return new CommandResult(0, CommandStatus.Committed, "");
        }
        catch (Exception ex)
        {
            RecordFailure(extension.Id, ex);
            return new CommandResult(0, CommandStatus.Failed,
                $"Extension host update failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal bool IsExtensionEnabled(string extensionId, int playerId)
        => _bridge?.IsExtensionEnabled(extensionId, playerId) == true;

    internal ExtensionManifestEntry[] Manifest()
        => _extensions.Values.Select(x => x.Manifest).OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();

    internal void Attach(IExtensionNetworkBridge bridge)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    }

    /// <summary>Attached once at startup: the game outlives every session.</summary>
    internal void AttachGame(IExtensionGameBridge game)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
    }

    /// <summary>
    /// Called whenever CairnMP hears a player's presence. Raises
    /// <see cref="PlayerPresenceChanged"/> once per change of activity or scene.
    /// </summary>
    internal void ObservePresence(int playerId)
    {
        if (!TryGetPresence(playerId, out var presence)) return;
        if (_reportedPresences.TryGetValue(playerId, out var reported) &&
            reported.Activity == presence.Activity &&
            string.Equals(reported.SceneName, presence.SceneName, StringComparison.Ordinal))
            return;
        _reportedPresences[playerId] = presence;
        SafeInvoke(PlayerPresenceChanged, presence, "PlayerPresenceChanged");
    }

    internal void NotifySessionReady() => SafeInvoke(SessionReady, "SessionReady");

    internal void NotifyPlayerJoined(MultiplayerPlayer player) => SafeInvoke(PlayerJoined, player, "PlayerJoined");

    internal void NotifyPlayerLeft(MultiplayerPlayer player)
    {
        if (IsHost)
        {
            var scopedKeys = _officialStates.Keys.Where(key => key.scopePlayerId == player.Id).ToArray();
            foreach (var key in scopedKeys)
            {
                var previous = _officialStates[key];
                var removal = new ServerExtensionState
                {
                    ExtensionId = previous.ExtensionId,
                    StateId = previous.StateId,
                    ScopePlayerId = player.Id,
                    Revision = previous.Revision + 1,
                    Removed = true,
                    Payload = Array.Empty<byte>(),
                };
                _officialStates.Remove(key);
                ApplyState(removal);
                _bridge.BroadcastState(removal, removal.ExtensionId);
            }
        }
        foreach (var stream in _streams.Values)
            stream.budget.Remove(player.Id);
        _reportedPresences.Remove(player.Id);
        SafeInvoke(PlayerLeft, player, "PlayerLeft");
    }

    internal void Detach()
    {
        if (_bridge == null) return;
        _bridge = null;
        foreach (var pending in _pendingCommands.Values)
            pending.Completion.TrySetResult(new CommandResult(0, CommandStatus.Unavailable, "Session ended."));
        _pendingCommands.Clear();
        if (IsOnGameThread) DrainCompletionCallbacks();
        foreach (var state in _states.Values)
            state.Reset();
        _officialStates.Clear();
        _stateAssembler.Clear();
        foreach (var stream in _streams.Values)
            stream.budget.Clear();
        _commandRates.Clear();
        _reportedPresences.Clear();
        _extensionFailures.Clear();
        _disabledExtensions.Clear();
        SafeInvoke(SessionEnded, "SessionEnded");
    }

    internal void CompleteCommand(ServerExtensionCommandResult result)
    {
        if (_pendingCommands.TryRemove(result.RequestId, out var pending))
            pending.Completion.TrySetResult(new CommandResult(result.RequestId, (CommandStatus)result.Status, result.Reason));
    }

    internal void Tick()
    {
        ExpirePendingCommands(DateTime.UtcNow);
        DrainCompletionCallbacks();
    }

    internal void ExpirePendingCommands(DateTime now)
    {
        if (_pendingCommands.Count == 0) return;
        foreach (var pair in _pendingCommands)
        {
            if (pair.Value.Deadline > now) continue;
            var requestId = pair.Key;
            if (!_pendingCommands.TryRemove(requestId, out var pending)) continue;
            pending.Completion.TrySetResult(new CommandResult(requestId, CommandStatus.TimedOut,
                "The authoritative host did not answer before the timeout."));
        }
    }

    internal void ApplyEvent(ServerExtensionEvent packet)
    {
        if (_disabledExtensions.Contains(packet.ExtensionId ?? "")) return;
        if (!_events.TryGetValue((packet.ExtensionId ?? "", packet.EventId ?? ""), out var handle)) return;
        try { handle.Apply(packet.SourcePlayerId, packet.Payload ?? Array.Empty<byte>()); }
        catch (Exception ex) { RecordFailure(packet.ExtensionId, ex); }
    }

    internal void ApplyState(ServerExtensionState packet)
    {
        if (_disabledExtensions.Contains(packet.ExtensionId ?? "")) return;
        if (!_states.TryGetValue((packet.ExtensionId ?? "", packet.StateId ?? ""), out var handle)) return;
        // A whole value replaces any older one still arriving in chunks.
        _stateAssembler.Discard(packet.ExtensionId, packet.StateId, packet.ScopePlayerId);
        try { handle.Apply(packet.ScopePlayerId, packet.Revision, packet.Removed, packet.Payload ?? Array.Empty<byte>()); }
        catch (Exception ex) { RecordFailure(packet.ExtensionId, ex); }
    }

    internal void ApplyStateChunk(ServerExtensionStateChunk chunk)
    {
        if (_disabledExtensions.Contains(chunk.ExtensionId ?? "")) return;
        if (!_states.ContainsKey((chunk.ExtensionId ?? "", chunk.StateId ?? ""))) return;
        switch (_stateAssembler.Add(chunk, out var completed, out var reason))
        {
            case StateChunkOutcome.Completed:
                ApplyState(completed);
                break;
            case StateChunkOutcome.Dropped:
                _bridge?.ReportExtensionFailure(chunk.ExtensionId,
                    $"Dropped a chunk of state '{chunk.StateId}' from the host: {reason}.");
                break;
        }
    }

    internal IReadOnlyList<ServerExtensionState> SnapshotFor(string extensionId)
        => _officialStates.Values
            .Where(state => string.Equals(state.ExtensionId, extensionId, StringComparison.Ordinal))
            .OrderBy(state => state.StateId, StringComparer.Ordinal)
            .ThenBy(state => state.ScopePlayerId)
            .ToArray();

    private bool Commit(ExtensionTransaction transaction)
    {
        bool postCommitFailed = false;
        foreach (var state in transaction.States)
            state.Handle.Validate(state.Payload, state.Removed);
        foreach (var multiplayerEvent in transaction.Events)
            multiplayerEvent.Handle.Validate(multiplayerEvent.Payload);

        foreach (var state in transaction.States)
        {
            var key = (transaction.ExtensionId, state.StateId, state.ScopePlayerId);
            var packet = new ServerExtensionState
            {
                ExtensionId = transaction.ExtensionId,
                StateId = state.StateId,
                ScopePlayerId = state.ScopePlayerId,
                Revision = state.Revision,
                Removed = state.Removed,
                Payload = state.Payload,
            };
            if (state.Removed) _officialStates.Remove(key);
            else _officialStates[key] = packet;
            state.Handle.Apply(state.ScopePlayerId, state.Revision, state.Removed, state.Payload);
            _bridge.BroadcastState(packet, transaction.ExtensionId);
        }
        foreach (var multiplayerEvent in transaction.Events)
            Publish(transaction, multiplayerEvent);

        foreach (var effect in transaction.AfterCommitEffects)
        {
            try { effect(); }
            catch (Exception ex)
            {
                postCommitFailed = true;
                RecordFailure(transaction.ExtensionId, ex);
                _bridge.ReportExtensionFailure(transaction.ExtensionId, $"Post-commit effect failed: {ex}");
            }
        }
        return postCommitFailed;
    }

    private void Publish(ExtensionTransaction transaction, StagedEvent multiplayerEvent)
    {
        var packet = new ServerExtensionEvent
        {
            SourcePlayerId = transaction.SourcePlayerId,
            ExtensionId = transaction.ExtensionId,
            EventId = multiplayerEvent.EventId,
            Payload = multiplayerEvent.Payload,
        };
        if (multiplayerEvent.Recipients == null)
        {
            multiplayerEvent.Handle.Apply(transaction.SourcePlayerId, multiplayerEvent.Payload);
            _bridge.BroadcastEvent(packet, transaction.ExtensionId);
            return;
        }

        foreach (var playerId in multiplayerEvent.Recipients)
        {
            if (playerId == LocalPlayerId)
                multiplayerEvent.Handle.Apply(transaction.SourcePlayerId, multiplayerEvent.Payload);
            else
                _bridge.SendEvent(packet, transaction.ExtensionId, playerId);
        }
    }

    /// <summary>Whether this commit would leave a third-party extension holding too much state.</summary>
    private bool ExceedsStateBudget(ExtensionTransaction transaction, out string reason)
    {
        reason = null;
        if (transaction.States.Count == 0 || IsPrivileged(transaction.ExtensionId)) return false;

        var staged = new Dictionary<(string stateId, int scopePlayerId), int>();
        foreach (var state in transaction.States)
            staged[(state.StateId, state.ScopePlayerId)] = state.Payload.Length;
        long total = staged.Values.Sum(length => (long)length);
        foreach (var pair in _officialStates)
        {
            if (pair.Key.extensionId != transaction.ExtensionId ||
                staged.ContainsKey((pair.Key.stateId, pair.Key.scopePlayerId)))
                continue;
            total += pair.Value.Payload?.Length ?? 0;
        }

        if (total <= MaxStateBytesPerExtension) return false;
        reason = $"Extension '{transaction.ExtensionId}' would hold {total} bytes of state, above the {MaxStateBytesPerExtension}-byte limit.";
        return true;
    }

    /// <summary>
    /// Players' commands can fill a mod's state, so a full budget refuses the commit without
    /// counting against the mod: three such commands would switch it off for everyone.
    /// </summary>
    private CommandResult RefuseOverBudget(uint requestId, string extensionId, string reason)
    {
        _bridge?.ReportExtensionFailure(extensionId, reason);
        return new CommandResult(requestId, CommandStatus.Rejected, reason);
    }

    private bool ConsumeCommandBudget(int playerId, string extensionId, string commandId)
    {
        if (IsPrivileged(extensionId)) return true;

        var key = (playerId, extensionId ?? "", commandId ?? "");
        var now = DateTime.UtcNow;
        if (!_commandRates.TryGetValue(key, out var window) || now - window.Start >= CommandRateWindow)
        {
            _commandRates[key] = new RateWindow(now, 1);
            return true;
        }
        if (window.Count >= MaxCommandsPerWindow) return false;
        _commandRates[key] = new RateWindow(window.Start, window.Count + 1);
        return true;
    }

    private void RecordFailure(string extensionId, Exception exception)
    {
        extensionId ??= "";
        if (IsPrivileged(extensionId))
        {
            // Reported so it shows up in the logs, but never disabled: cutting one of our
            // own features off mid-session would desync the players instead of protecting them.
            _bridge?.ReportExtensionFailure(extensionId, exception.ToString());
            return;
        }

        int count = _extensionFailures.TryGetValue(extensionId, out var current) ? current + 1 : 1;
        _extensionFailures[extensionId] = count;
        _bridge?.ReportExtensionFailure(extensionId,
            $"Failure {count}/{CircuitBreakerFailureThreshold}: {exception}");
        if (count < CircuitBreakerFailureThreshold || !_disabledExtensions.Add(extensionId)) return;
        string reason = $"Disabled after {count} failures during this session.";
        SafeInvoke(ExtensionDisabled, extensionId, reason, "ExtensionDisabled");
        _bridge?.ReportExtensionFailure(extensionId, reason);
    }

    private void SafeInvoke(Action handlers, string eventName)
    {
        if (handlers == null) return;
        foreach (var handler in handlers.GetInvocationList().OfType<Action>())
        {
            try { handler(); }
            catch (Exception ex) { _bridge?.ReportExtensionFailure("cairnmp.api", $"{eventName} subscriber failed: {ex}"); }
        }
    }

    private void SafeInvoke<T>(Action<T> handlers, T value, string eventName)
    {
        if (handlers == null) return;
        foreach (var handler in handlers.GetInvocationList().OfType<Action<T>>())
        {
            try { handler(value); }
            catch (Exception ex) { _bridge?.ReportExtensionFailure("cairnmp.api", $"{eventName} subscriber failed: {ex}"); }
        }
    }

    private void SafeInvoke<T1, T2>(Action<T1, T2> handlers, T1 first, T2 second, string eventName)
    {
        if (handlers == null) return;
        foreach (var handler in handlers.GetInvocationList().OfType<Action<T1, T2>>())
        {
            try { handler(first, second); }
            catch (Exception ex) { _bridge?.ReportExtensionFailure("cairnmp.api", $"{eventName} subscriber failed: {ex}"); }
        }
    }

    private MultiplayerPlayer FindPlayer(int playerId)
        => TryGetPlayer(playerId, out var player) ? player : default;

    private uint NextRequestId()
    {
        uint id = unchecked((uint)Interlocked.Increment(ref _nextRequestId));
        if (id == 0) id = unchecked((uint)Interlocked.Increment(ref _nextRequestId));
        return id;
    }

    private static void ValidateContract(MultiplayerExtension extension, string kind, string contractId,
        params object[] required)
    {
        if (extension == null) throw new ArgumentNullException(nameof(extension));
        if (!IsValidContractId(contractId))
            throw new ArgumentException(
                $"The {kind} id '{contractId}' of extension '{extension.Id}' is invalid: use 1-64 lowercase ASCII characters, letters, digits, '.', '-' or '_'.",
                nameof(contractId));
        if (required.Any(value => value == null)) throw new ArgumentNullException(nameof(required));
    }

    private static bool IsValidContractId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            if ((c < 'a' || c > 'z') && (c < '0' || c > '9') && c != '.' && c != '-' && c != '_')
                return false;
        }
        return true;
    }

    private static InvalidOperationException DuplicateContract(string kind, string extensionId, string contractId)
        => new($"Extension '{extensionId}' already registered {kind} '{contractId}'.");
}
