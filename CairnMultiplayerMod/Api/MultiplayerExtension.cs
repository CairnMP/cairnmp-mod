using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CairnMultiplayerMod.Internal.Extensions;

namespace CairnMultiplayer.Api;

/// <summary>Registered third-party integration and factory for its managed contracts.</summary>
public sealed class MultiplayerExtension
{
    internal MultiplayerExtension(ExtensionRuntime runtime, ExtensionDefinition definition)
    {
        Runtime = runtime;
        Definition = definition;
    }

    internal ExtensionRuntime Runtime { get; }
    internal ExtensionDefinition Definition { get; }

    public string Id => Definition.Manifest.Id;
    public Version Version => System.Version.Parse(Definition.Manifest.Version);

    public MultiplayerCommand<TRequest> RegisterCommand<TRequest>(
        string commandId,
        Action<HostCommandContext<TRequest>> handler,
        PayloadCodec<TRequest> codec = null)
        => Runtime.RegisterCommand(this, commandId, handler, codec ?? PayloadCodec<TRequest>.Json);

    public ReplicatedState<T> RegisterState<T>(string stateId, PayloadCodec<T> codec = null)
        => Runtime.RegisterState(this, stateId, codec ?? PayloadCodec<T>.Json);

    /// <summary>
    /// Registers a value each player sets for themselves with <see cref="OwnedState{T}.SetMine"/>.
    /// On the host, <paramref name="validate"/> sees each write before it is stored: return null
    /// to accept it, or the reason to refuse it. The state id shares the namespace of
    /// <see cref="RegisterState{T}"/>.
    /// </summary>
    public OwnedState<T> RegisterOwnedState<T>(
        string stateId,
        Func<MultiplayerPlayer, T, string> validate = null,
        PayloadCodec<T> codec = null)
        => Runtime.RegisterOwnedState(this, stateId, validate, codec ?? PayloadCodec<T>.Json);

    public MultiplayerEvent<T> RegisterEvent<T>(string eventId, PayloadCodec<T> codec = null)
        => Runtime.RegisterEvent(this, eventId, codec ?? PayloadCodec<T>.Json);

    public MultiplayerStream<T> RegisterStream<T>(string streamId, PayloadCodec<T> codec = null)
        => Runtime.RegisterStream(this, streamId, codec ?? PayloadCodec<T>.Json);

    public bool IsEnabledForPlayer(int playerId) => Runtime.IsExtensionEnabled(Id, playerId);

    /// <summary>Runs a host-originated atomic update without manufacturing a client command.</summary>
    public CommandResult Commit(Action<AuthoritativeContext> buildEffects)
        => Runtime.CommitHostEffects(this, buildEffects);

    /// <summary>
    /// Adds a line to the local player's chat, as CairnMP's own notices are. Line breaks
    /// become spaces, and the line stops at 200 characters. Game thread only.
    /// </summary>
    public void AddChatLine(string text) => Runtime.AddChatLine(this, text);

    /// <summary>
    /// Adds "/name" to the local player's chat. /help lists it with its usage and description,
    /// and Tab completes each &lt;player&gt; the usage names. <paramref name="run"/> receives
    /// the text after the name, on the game thread. A name CairnMP or another mod has is
    /// refused. Outside a session, the chat opens while a mod has a command. Dispose the result
    /// to remove the command. Game thread only.
    /// </summary>
    public IDisposable RegisterChatCommand(string name, string usage, string description, Action<string> run)
        => Runtime.RegisterChatCommand(this, name, usage, description, run);

    /// <summary>
    /// Shows a line at the top left of the local player's screen for <paramref name="seconds"/>.
    /// Showing the same id again replaces it. At most 120 characters. Game thread only.
    /// </summary>
    public void ShowMessage(string messageId, string text, float seconds)
        => Runtime.ShowMessage(this, messageId, text, seconds);

    /// <summary>Hides a line <see cref="ShowMessage"/> put up. Game thread only.</summary>
    public void HideMessage(string messageId) => Runtime.HideMessage(this, messageId);

    /// <summary>
    /// On the host: moves a player who is in game, the host included, as /bring does, onto
    /// the floor under the position. Their game still refuses while they climb, fall or rest
    /// in a bivouac, and tells them. True when the host's climber is on the way, or the
    /// request left for another player. Game thread only.
    /// </summary>
    public bool TeleportPlayer(int playerId, Vector3 position, float yawDegrees)
        => Runtime.TeleportPlayer(this, playerId, position, yawDegrees);

    /// <summary>
    /// Turns CairnMP functions off for the local player while your mod runs an activity of its
    /// own, until you dispose the result. With several contexts held, by any mods, a function
    /// is off as soon as one of them turns it off. Request and dispose it on the game thread.
    /// </summary>
    public IDisposable RequestContext(SessionContext context) => Runtime.RequestContext(this, context);
}

/// <summary>A typed client-to-host command.</summary>
public sealed class MultiplayerCommand<TRequest>
{
    internal MultiplayerCommand(ExtensionRuntime runtime, string extensionId, string commandId, PayloadCodec<TRequest> codec)
    {
        Runtime = runtime;
        ExtensionId = extensionId;
        CommandId = commandId;
        Codec = codec;
    }

    internal ExtensionRuntime Runtime { get; }
    internal string ExtensionId { get; }
    internal string CommandId { get; }
    internal PayloadCodec<TRequest> Codec { get; }

    /// <summary>
    /// Sends the command and calls <paramref name="onResult"/> with the host's answer on the
    /// game thread, where touching Cairn and Unity is safe. On the host it is called before
    /// <c>Send</c> returns. Never throws.
    /// </summary>
    public void Send(TRequest request, Action<CommandResult> onResult)
        => Runtime.SendCommand(this, request, onResult);

    /// <summary>Sends the command without waiting for the answer. A refusal is logged.</summary>
    public void Send(TRequest request) => Runtime.SendCommand(this, request, null);

    /// <summary>
    /// Sends the command and returns the host's answer as a task. Code after an <c>await</c>
    /// may resume off the game thread: prefer <see cref="Send(TRequest, Action{CommandResult})"/>
    /// when the answer touches the game.
    /// </summary>
    public Task<CommandResult> SendAsync(TRequest request, CancellationToken cancellationToken = default)
        => Runtime.SendCommandAsync(this, request, cancellationToken);
}
