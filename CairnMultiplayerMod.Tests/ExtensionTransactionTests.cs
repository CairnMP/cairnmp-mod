using System;
using System.Collections.Generic;
using CairnMultiplayer.Api;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Extensions;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class ExtensionTransactionTests
{
    [Fact]
    public void SuccessfulCommandCommitsStateAndEventTogether()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.atomic", new Version(1, 0, 0)));
        var state = extension.RegisterState<int>("score");
        var multiplayerEvent = extension.RegisterEvent<string>("announced");
        var stateChanges = 0;
        var receivedEvents = 0;
        state.Changed += _ => stateChanges++;
        multiplayerEvent.Received += _ => receivedEvents++;
        var command = extension.RegisterCommand<int>("add", context =>
        {
            context.Set(state, context.Request);
            context.Broadcast(multiplayerEvent, "committed");
        });
        runtime.Attach(bridge);

        var result = runtime.ExecuteHostCommand(1, Packet(command, 7));

        Assert.True(result.Committed);
        Assert.True(state.TryGet(out var score));
        Assert.Equal(7, score);
        Assert.Equal(1, stateChanges);
        Assert.Equal(1, receivedEvents);
        Assert.Single(bridge.States);
        Assert.Single(bridge.Events);
    }

    [Fact]
    public void RejectedCommandRollsBackAllManagedEffects()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.reject", new Version(1, 0, 0)));
        var state = extension.RegisterState<int>("score");
        var multiplayerEvent = extension.RegisterEvent<string>("announced");
        var command = extension.RegisterCommand<int>("add", context =>
        {
            context.Set(state, context.Request);
            context.Broadcast(multiplayerEvent, "must-not-leak");
            context.Reject("not allowed");
        });
        runtime.Attach(bridge);

        var result = runtime.ExecuteHostCommand(1, Packet(command, 7));

        Assert.Equal(CommandStatus.Rejected, result.Status);
        Assert.False(state.TryGet(out _));
        Assert.Empty(bridge.States);
        Assert.Empty(bridge.Events);
    }

    [Fact]
    public void ThrowingCommandRollsBackAllManagedEffects()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.throwing", new Version(1, 0, 0)));
        var state = extension.RegisterState<int>("score");
        var command = extension.RegisterCommand<int>("add", context =>
        {
            context.Set(state, context.Request);
            throw new InvalidOperationException("boom");
        });
        runtime.Attach(bridge);

        var result = runtime.ExecuteHostCommand(1, Packet(command, 7));

        Assert.Equal(CommandStatus.Failed, result.Status);
        Assert.Contains("boom", result.Reason);
        Assert.False(state.TryGet(out _));
        Assert.Empty(bridge.States);
    }

    [Fact]
    public void CommandCannotMutateAnotherExtensionsState()
    {
        var runtime = HostRuntime(out var bridge);
        var first = runtime.Register(new ExtensionRegistration("com.example.first", new Version(1, 0, 0)));
        var second = runtime.Register(new ExtensionRegistration("com.example.second", new Version(1, 0, 0)));
        var foreignState = second.RegisterState<int>("score");
        var command = first.RegisterCommand<int>("steal", context => context.Set(foreignState, 99));
        runtime.Attach(bridge);

        var result = runtime.ExecuteHostCommand(1, Packet(command, 0));

        Assert.Equal(CommandStatus.Failed, result.Status);
        Assert.False(foreignState.TryGet(out _));
        Assert.Empty(bridge.States);
    }

    [Fact]
    public void RepeatedHandlerFailuresOpenOnlyThatExtensionsCircuitBreaker()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.unstable", new Version(1, 0, 0)));
        var calls = 0;
        var command = extension.RegisterCommand<int>("fail", _ =>
        {
            calls++;
            throw new InvalidOperationException("boom");
        });
        runtime.Attach(bridge);

        Assert.Equal(CommandStatus.Failed, runtime.ExecuteHostCommand(1, Packet(command, 0)).Status);
        Assert.Equal(CommandStatus.Failed, runtime.ExecuteHostCommand(1, Packet(command, 0)).Status);
        Assert.Equal(CommandStatus.Failed, runtime.ExecuteHostCommand(1, Packet(command, 0)).Status);
        var isolated = runtime.ExecuteHostCommand(1, Packet(command, 0));

        Assert.Equal(3, calls);
        Assert.Equal(CommandStatus.Unavailable, isolated.Status);
        Assert.Contains("disabled", isolated.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PostCommitFailureCannotUndoCommittedManagedState()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.effect", new Version(1, 0, 0)));
        var state = extension.RegisterState<int>("score");
        var command = extension.RegisterCommand<int>("apply", context =>
        {
            context.Set(state, 5);
            context.AfterCommit(() => throw new InvalidOperationException("external mutation failed"));
        });
        runtime.Attach(bridge);

        var result = runtime.ExecuteHostCommand(1, Packet(command, 0));

        Assert.True(result.Committed);
        Assert.True(state.TryGet(out var value));
        Assert.Equal(5, value);
        Assert.Single(bridge.States);
    }

    [Fact]
    public void CommandSpamIsRejectedWithoutInvokingTheHandler()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.ratelimit", new Version(1, 0, 0)));
        var calls = 0;
        var command = extension.RegisterCommand<int>("ping", _ => calls++);
        runtime.Attach(bridge);

        for (int i = 0; i < 120; i++)
            Assert.True(runtime.ExecuteHostCommand(1, Packet(command, i)).Committed);
        var rejected = runtime.ExecuteHostCommand(1, Packet(command, 121));

        Assert.Equal(120, calls);
        Assert.Equal(CommandStatus.Rejected, rejected.Status);
        Assert.Contains("rate limit", rejected.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async System.Threading.Tasks.Task ClientCommandCompletesAsTimedOutWhenHostDoesNotAnswer()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false);
        var extension = runtime.Register(new ExtensionRegistration("com.example.timeout", new Version(1, 0, 0)));
        var command = extension.RegisterCommand<int>("wait", _ => { });
        runtime.Attach(bridge);

        var pending = command.SendAsync(1);
        runtime.ExpirePendingCommands(DateTime.MaxValue);
        var result = await pending;

        Assert.Equal(CommandStatus.TimedOut, result.Status);
    }

    [Fact]
    public void HostCanCommitStateWithoutSendingACommandToItself()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.hoststate", new Version(1, 0, 0)));
        var state = extension.RegisterState<string>("phase");
        runtime.Attach(bridge);

        var result = extension.Commit(context => context.Set(state, "summit"));

        Assert.True(result.Committed);
        Assert.True(state.TryGet(out var phase));
        Assert.Equal("summit", phase);
        Assert.Single(bridge.States);
    }

    [Fact]
    public void DetachClearsStateAndAcceptsLowerRevisionFromNextSession()
    {
        var runtime = new ExtensionRuntime();
        var extension = runtime.Register(new ExtensionRegistration(
            "com.example.reconnect", new Version(1, 0, 0)));
        var state = extension.RegisterState<string>("phase");
        runtime.Attach(new FakeBridge(isHost: false));
        runtime.ApplyState(new ServerExtensionState
        {
            ExtensionId = extension.Id,
            StateId = "phase",
            Revision = 100,
            Payload = PayloadCodec<string>.Json.Serialize("old-session"),
        });

        runtime.Detach();

        Assert.False(state.TryGet(out _));

        runtime.Attach(new FakeBridge(isHost: false));
        runtime.ApplyState(new ServerExtensionState
        {
            ExtensionId = extension.Id,
            StateId = "phase",
            Revision = 1,
            Payload = PayloadCodec<string>.Json.Serialize("new-session"),
        });

        Assert.True(state.TryGet(out var phase));
        Assert.Equal("new-session", phase);
    }

    [Theory]
    [InlineData("cairnmp")]
    [InlineData("cairnmp.core")]
    [InlineData("cairnmp.anything")]
    [InlineData("cairnmp-core")]
    public void AnotherModCannotTakeAnIdReservedForCairnMP(string id)
    {
        var runtime = new ExtensionRuntime();

        var error = Assert.Throws<ArgumentException>(
            () => runtime.Register(new ExtensionRegistration(id, new Version(1, 0, 0))));

        Assert.Contains("reserved", error.Message);
    }

    [Fact]
    public void CairnMPStillRegistersItsOwnReservedId()
    {
        var runtime = new ExtensionRuntime();
        runtime.Register(new ExtensionRegistration("cairnmpfans.chat", new Version(1, 0, 0)));

        var core = runtime.RegisterPrivileged(new ExtensionRegistration("cairnmp.core", new Version(2, 9, 1)));

        Assert.Equal("cairnmp.core", core.Id);
    }

    [Fact]
    public void MalformedRequestsAreRejectedWithoutSwitchingTheExtensionOff()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.malformed", new Version(1, 0, 0)));
        var calls = 0;
        var command = extension.RegisterCommand<int>("add", _ => calls++);
        runtime.Attach(bridge);
        var garbage = Packet(command, 0);
        garbage.Payload = "not json"u8.ToArray();

        for (int i = 0; i < 5; i++)
        {
            var rejected = runtime.ExecuteHostCommand(2, garbage);
            Assert.Equal(CommandStatus.Rejected, rejected.Status);
            Assert.Equal("Malformed request.", rejected.Reason);
        }
        var valid = runtime.ExecuteHostCommand(2, Packet(command, 1));

        Assert.True(valid.Committed);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ANullRequestNeverReachesTheHandler()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.nullable", new Version(1, 0, 0)));
        var calls = 0;
        var command = extension.RegisterCommand<Move>("move", _ => calls++);
        runtime.Attach(bridge);
        var packet = Packet(command, new Move { Steps = 1 });
        packet.Payload = "null"u8.ToArray();

        var result = runtime.ExecuteHostCommand(2, packet);

        Assert.Equal(CommandStatus.Rejected, result.Status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void OnTheHostSendAnswersBeforeItReturns()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.hostsend", new Version(1, 0, 0)));
        var command = extension.RegisterCommand<int>("add", _ => { });
        runtime.Attach(bridge);
        CommandResult? answer = null;

        command.Send(1, result => answer = result);

        Assert.True(answer?.Committed);
    }

    [Fact]
    public void OnAClientSendAnswersOnTheGameLoopOnceTheHostReplies()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false);
        var extension = runtime.Register(new ExtensionRegistration("com.example.clientsend", new Version(1, 0, 0)));
        var command = extension.RegisterCommand<int>("add", _ => { });
        runtime.Attach(bridge);
        CommandResult? answer = null;

        command.Send(1, result => answer = result);
        runtime.Tick();
        Assert.Null(answer);

        runtime.CompleteCommand(new ServerExtensionCommandResult
        {
            RequestId = Assert.Single(bridge.SentCommands).RequestId,
            Status = ExtensionCommandStatus.Committed,
        });
        Assert.Null(answer);
        runtime.Tick();

        Assert.True(answer?.Committed);
    }

    [Fact]
    public void CommandsSentBeforeAdmissionAreUnavailableAtOnce()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false) { IsSessionReady = false };
        var extension = runtime.Register(new ExtensionRegistration("com.example.early", new Version(1, 0, 0)));
        var command = extension.RegisterCommand<int>("add", _ => { });
        runtime.Attach(bridge);
        CommandResult? answer = null;

        command.Send(1, result => answer = result);

        Assert.Equal(CommandStatus.Unavailable, answer?.Status);
        Assert.Empty(bridge.SentCommands);
    }

    [Fact]
    public void StateHelpersReadGlobalAndPerPlayerValuesApart()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.board", new Version(1, 0, 0)));
        var best = extension.RegisterState<int>("best");
        runtime.Attach(bridge);

        Assert.Equal(-1, best.Get(-1));
        extension.Commit(context =>
        {
            context.Set(best, 30);
            context.SetForPlayer(best, 1, 42);
            context.SetForPlayer(best, 2, 57);
        });
        extension.Commit(context => context.RemoveForPlayer(best, 1));

        Assert.Equal(30, best.Get());
        Assert.Equal(57, best.GetForPlayer(2));
        Assert.Equal(0, best.GetForPlayer(1));
        Assert.Equal(new[] { 2 }, best.PlayerValues.Keys);
    }

    [Fact]
    public void PlayersAndPresenceComeFromTheSession()
    {
        var runtime = HostRuntime(out var bridge);
        bridge.Presences[1] = new PlayerPresence(1, PlayerActivity.InGame, "2_Kami");

        Assert.False(runtime.TryGetPlayer(1, out _));
        runtime.Attach(bridge);

        Assert.True(runtime.TryGetPlayer(1, out var host));
        Assert.Equal("Host", host.Name);
        Assert.False(runtime.TryGetPlayer(7, out _));
        Assert.True(runtime.TryGetPresence(1, out var presence));
        Assert.Equal(PlayerActivity.InGame, presence.Activity);
        Assert.Equal("2_Kami", presence.SceneName);
    }

    private sealed class Move
    {
        public int Steps { get; set; }
    }

    private static ExtensionRuntime HostRuntime(out FakeBridge bridge)
    {
        var runtime = new ExtensionRuntime();
        bridge = new FakeBridge();
        return runtime;
    }

    private static ClientExtensionCommand Packet<T>(MultiplayerCommand<T> command, T request)
        => new()
        {
            RequestId = 1,
            ExtensionId = command.ExtensionId,
            CommandId = command.CommandId,
            Payload = command.Codec.Serialize(request),
        };

    private sealed class FakeBridge : IExtensionNetworkBridge
    {
        private readonly bool _isHost;
        internal FakeBridge(bool isHost = true) => _isHost = isHost;
        public bool IsConnected => true;
        public bool IsSessionReady { get; set; } = true;
        public bool IsHost => _isHost;
        public int LocalPlayerId => 1;
        public MultiplayerPlayer LocalPlayer => new(1, "Host", isLocal: true, isHost: true);
        public IReadOnlyList<MultiplayerPlayer> Players => new[] { LocalPlayer };
        public List<ServerExtensionEvent> Events { get; } = new();
        public List<ServerExtensionState> States { get; } = new();
        public List<ClientExtensionCommand> SentCommands { get; } = new();
        public Dictionary<int, PlayerPresence> Presences { get; } = new();

        public bool TryGetPlayer(int playerId, out MultiplayerPlayer player)
        {
            foreach (var candidate in Players)
            {
                if (candidate.Id != playerId) continue;
                player = candidate;
                return true;
            }
            player = default;
            return false;
        }

        public bool TryGetPresence(int playerId, out PlayerPresence presence)
            => Presences.TryGetValue(playerId, out presence);

        public bool IsExtensionEnabled(string extensionId, int playerId) => true;
        public void SendCommand(ClientExtensionCommand command) => SentCommands.Add(command);
        public void SendCommandResult(int targetPlayerId, ServerExtensionCommandResult result) { }
        public void BroadcastEvent(ServerExtensionEvent multiplayerEvent, string extensionId) => Events.Add(multiplayerEvent);
        public void BroadcastState(ServerExtensionState state, string extensionId) => States.Add(state);
        public void ReportExtensionFailure(string extensionId, string message) { }
    }
}
