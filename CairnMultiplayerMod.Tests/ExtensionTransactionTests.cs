using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using CairnMultiplayer.Api;
using CairnMultiplayer.Shared;
using CairnMultiplayer.Shared.Extensions;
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
    public void AModTheCircuitBreakerSwitchedOffKeepsItsContextsUntilItDisposesThem()
    {
        var runtime = HostRuntime(out var bridge);
        var gym = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var command = gym.RegisterCommand<int>("fail", _ => throw new InvalidOperationException("boom"));
        runtime.Attach(bridge);
        var context = gym.RequestContext(new SessionContext { PitonSync = false });

        for (int i = 0; i < 3; i++)
            runtime.ExecuteHostCommand(1, Packet(command, 0));

        Assert.Equal(CommandStatus.Unavailable, runtime.ExecuteHostCommand(1, Packet(command, 0)).Status);
        Assert.False(runtime.Context.PitonSync);
        context.Dispose();
        Assert.True(runtime.Context.PitonSync);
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

    [Fact]
    public void AStateMayHoldUpToOneMebibyteButAnEventStaysSmall()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var layout = extension.RegisterState("layout", Bytes);
        var announced = extension.RegisterEvent("announced", Bytes);
        runtime.Attach(bridge);

        var largest = extension.Commit(context => context.Set(layout, new byte[Protocol.MaxExtensionStateBytes]));
        var tooLarge = extension.Commit(context => context.Set(layout, new byte[Protocol.MaxExtensionStateBytes + 1]));
        var largeEvent = extension.Commit(context =>
            context.Broadcast(announced, new byte[Protocol.MaxExtensionPayloadBytes + 1]));

        Assert.True(largest.Committed);
        Assert.Equal(CommandStatus.Failed, tooLarge.Status);
        Assert.Equal(CommandStatus.Failed, largeEvent.Status);
        Assert.Equal(Protocol.MaxExtensionStateBytes, layout.Get().Length);
    }

    [Fact]
    public void AnExtensionCannotHoldMoreStateThanItsBudget()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var layout = extension.RegisterState("layout", Bytes);
        runtime.Attach(bridge);
        int fits = ExtensionRuntime.MaxStateBytesPerExtension / Protocol.MaxExtensionStateBytes;
        for (int player = 1; player <= fits; player++)
        {
            int scope = player;
            Assert.True(extension.Commit(context =>
                context.SetForPlayer(layout, scope, new byte[Protocol.MaxExtensionStateBytes])).Committed);
        }

        var overBudget = extension.Commit(context =>
            context.SetForPlayer(layout, fits + 1, new byte[Protocol.MaxExtensionStateBytes]));
        var replacement = extension.Commit(context =>
            context.SetForPlayer(layout, 1, new byte[Protocol.MaxExtensionStateBytes]));

        Assert.Equal(CommandStatus.Rejected, overBudget.Status);
        Assert.Contains("limit", overBudget.Reason);
        Assert.True(replacement.Committed);
    }

    [Fact]
    public void PlayersFillingTheStateBudgetDoNotSwitchTheExtensionOff()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var layout = extension.RegisterState("layout", Bytes);
        var save = extension.RegisterCommand<int>("save", context =>
            context.SetForPlayer(layout, context.Request, new byte[Protocol.MaxExtensionStateBytes]));
        runtime.Attach(bridge);
        int fits = ExtensionRuntime.MaxStateBytesPerExtension / Protocol.MaxExtensionStateBytes;
        for (int player = 1; player <= fits; player++)
            Assert.True(runtime.ExecuteHostCommand(2, Packet(save, player)).Committed);

        for (int attempt = 0; attempt < 5; attempt++)
            Assert.Equal(CommandStatus.Rejected, runtime.ExecuteHostCommand(2, Packet(save, fits + 1)).Status);

        Assert.True(runtime.ExecuteHostCommand(2, Packet(save, 1)).Committed);
    }

    [Fact]
    public void ABackloggedExtensionWaitsWithoutBeingSwitchedOff()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var calls = 0;
        var command = extension.RegisterCommand<int>("add", _ => calls++);
        runtime.Attach(bridge);
        bridge.Backlogged = true;

        for (int i = 0; i < 5; i++)
            Assert.Equal(CommandStatus.Unavailable, runtime.ExecuteHostCommand(2, Packet(command, 1)).Status);
        Assert.Equal(CommandStatus.Unavailable, extension.Commit(_ => { }).Status);
        bridge.Backlogged = false;

        Assert.True(runtime.ExecuteHostCommand(2, Packet(command, 1)).Committed);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ChunksFromTheHostRebuildTheState()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var layout = extension.RegisterState("layout", Bytes);
        runtime.Attach(bridge);
        var payload = new byte[Protocol.MaxExtensionPayloadBytes * 3];
        new Random(3).NextBytes(payload);
        var chunks = ExtensionStateChunks.Split(new ServerExtensionState
        {
            ExtensionId = "com.example.gym",
            StateId = "layout",
            Revision = 4,
            Payload = payload,
        });

        runtime.ApplyStateChunk(chunks[0]);
        Assert.False(layout.TryGet(out _));
        foreach (var chunk in chunks.Skip(1))
            runtime.ApplyStateChunk(chunk);

        Assert.Equal(payload, layout.Get());
    }

    [Fact]
    public void AWholeNewerValueReplacesOneStillArrivingInChunks()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var layout = extension.RegisterState("layout", Bytes);
        runtime.Attach(bridge);
        var chunks = ExtensionStateChunks.Split(new ServerExtensionState
        {
            ExtensionId = "com.example.gym",
            StateId = "layout",
            Revision = 4,
            Payload = new byte[Protocol.MaxExtensionPayloadBytes * 3],
        });
        runtime.ApplyStateChunk(chunks[0]);

        runtime.ApplyState(new ServerExtensionState
        {
            ExtensionId = "com.example.gym",
            StateId = "layout",
            Revision = 5,
            Payload = new byte[] { 7 },
        });
        foreach (var chunk in chunks.Skip(1))
            runtime.ApplyStateChunk(chunk);

        Assert.Equal(new byte[] { 7 }, layout.Get());
    }

    [Fact]
    public void ADisplayNameLongerThanTheLimitIsRefused()
    {
        var runtime = new ExtensionRuntime();

        Assert.Throws<ArgumentException>(() => runtime.Register(
            new ExtensionRegistration("com.example.gym", new Version(1, 0, 0))
            {
                DisplayName = new string('x', Protocol.MaxExtensionDisplayNameLength + 1),
            }));
        runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)) { DisplayName = "Custom Gym" });

        Assert.Equal("Custom Gym", Assert.Single(runtime.Manifest()).DisplayName);
    }

    [Theory]
    [InlineData("Ghost")]
    [InlineData("")]
    public void AStreamIdFollowsTheContractIdRules(string streamId)
    {
        var runtime = new ExtensionRuntime();
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));

        Assert.Throws<ArgumentException>(() => extension.RegisterStream(streamId, Bytes));
    }

    [Fact]
    public void AStreamCannotBeRegisteredTwice()
    {
        var runtime = new ExtensionRuntime();
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        extension.RegisterStream("ghost", Bytes);

        Assert.Throws<InvalidOperationException>(() => extension.RegisterStream("ghost", Bytes));
    }

    [Fact]
    public void AStreamSendsOnlyWhatCanLeave()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false) { IsSessionReady = false };
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var ghost = extension.RegisterStream("ghost", Bytes);
        runtime.Attach(bridge);

        var beforeAdmission = ghost.Send(new byte[] { 1 });
        bridge.IsSessionReady = true;
        var sent = ghost.Send(new byte[] { 2 });
        var tooLarge = ghost.Send(new byte[Protocol.MaxExtensionStreamPayloadBytes + 1]);
        bridge.ExtensionsEnabled = false;
        var disabled = ghost.Send(new byte[] { 3 });

        Assert.False(beforeAdmission);
        Assert.True(sent);
        Assert.False(tooLarge);
        Assert.False(disabled);
        var only = Assert.Single(bridge.Streams);
        Assert.Equal("ghost", only.StreamId);
        Assert.Equal(new byte[] { 2 }, only.Payload);
    }

    [Fact]
    public void TheHostReadsAClientStreamBeforeRelayingIt()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var ghost = extension.RegisterStream<Move>("ghost");
        MultiplayerEventMessage<Move>? received = null;
        ghost.Received += message => received = message;
        runtime.Attach(bridge);

        var relayed = runtime.AcceptClientStream(2, StreamPacket("ghost", "{\"Steps\":3}"u8.ToArray()));
        var unknown = runtime.AcceptClientStream(2, StreamPacket("other", "{}"u8.ToArray()));

        Assert.True(relayed);
        Assert.False(unknown);
        Assert.Equal(2, received?.SourcePlayerId);
        Assert.Equal(3, received?.Payload.Steps);
    }

    [Fact]
    public void AMalformedStreamIsDroppedWithoutSwitchingTheExtensionOff()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var ghost = extension.RegisterStream<Move>("ghost");
        var command = extension.RegisterCommand<int>("add", _ => { });
        runtime.Attach(bridge);

        for (int i = 0; i < 5; i++)
            Assert.False(runtime.AcceptClientStream(2, StreamPacket("ghost", "not json"u8.ToArray())));

        Assert.True(runtime.ExecuteHostCommand(2, Packet(command, 1)).Committed);
        Assert.True(runtime.AcceptClientStream(2, StreamPacket("ghost", "{}"u8.ToArray())));
    }

    [Fact]
    public void AClientStreamingTooFastIsHeldToItsBudget()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        extension.RegisterStream("ghost", Bytes);
        runtime.Attach(bridge);

        int relayed = 0;
        for (int i = 0; i < 1000; i++)
            if (runtime.AcceptClientStream(2, StreamPacket("ghost", new byte[] { 1 })))
                relayed++;

        Assert.InRange(relayed, 1, 40);
    }

    [Fact]
    public void AClientStreamForAnExtensionItLacksIsDropped()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var ghost = extension.RegisterStream("ghost", Bytes);
        var deliveries = 0;
        ghost.Received += _ => deliveries++;
        runtime.Attach(bridge);
        bridge.ExtensionsEnabled = false;

        Assert.False(runtime.AcceptClientStream(2, StreamPacket("ghost", new byte[] { 1 })));
        Assert.Equal(0, deliveries);
    }

    [Fact]
    public void AStreamRelayedByTheHostReachesSubscribers()
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost: false);
        var extension = runtime.Register(new ExtensionRegistration("com.example.gym", new Version(1, 0, 0)));
        var ghost = extension.RegisterStream("ghost", Bytes);
        MultiplayerEventMessage<byte[]>? received = null;
        ghost.Received += message => received = message;
        runtime.Attach(bridge);

        runtime.ApplyStream(new ServerExtensionStream
        {
            FromPlayerId = 3,
            ExtensionId = "com.example.gym",
            StreamId = "ghost",
            Payload = new byte[] { 9 },
        });

        Assert.Equal(3, received?.SourcePlayerId);
        Assert.Equal(new byte[] { 9 }, received?.Payload);
    }

    private static readonly PayloadCodec<byte[]> Bytes = new(value => value, bytes => bytes);

    private static ClientExtensionStream StreamPacket(string streamId, byte[] payload) => new()
    {
        ExtensionId = "com.example.gym",
        StreamId = streamId,
        Payload = payload,
    };

    [Fact]
    public void AnEventSentToOnePlayerReachesOnlyThatPlayer()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.whisper", new Version(1, 0, 0)));
        var whisper = extension.RegisterEvent<string>("whisper");
        var heardOnHost = 0;
        whisper.Received += _ => heardOnHost++;
        runtime.Attach(bridge);

        var result = extension.Commit(context => context.SendTo(whisper, 2, "only you"));

        Assert.True(result.Committed);
        var sent = Assert.Single(bridge.TargetedEvents);
        Assert.Equal(2, sent.PlayerId);
        Assert.Equal("whisper", sent.Event.EventId);
        Assert.Empty(bridge.Events);
        Assert.Equal(0, heardOnHost);
    }

    [Fact]
    public void TheHostHearsAnEventSentToItOnceAmongOthers()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.team", new Version(1, 0, 0)));
        var call = extension.RegisterEvent<string>("call");
        var heardOnHost = 0;
        call.Received += _ => heardOnHost++;
        runtime.Attach(bridge);

        extension.Commit(context => context.SendTo(call, new[] { 1, 3, 3 }, "regroup"));

        Assert.Equal(1, heardOnHost);
        Assert.Equal(new[] { 3 }, bridge.TargetedEvents.Select(sent => sent.PlayerId));
        Assert.Empty(bridge.Events);
    }

    [Fact]
    public void ARejectedCommandSendsNoTargetedEvent()
    {
        var runtime = HostRuntime(out var bridge);
        var extension = runtime.Register(new ExtensionRegistration("com.example.whisper-reject", new Version(1, 0, 0)));
        var whisper = extension.RegisterEvent<string>("whisper");
        var command = extension.RegisterCommand<int>("tell", context =>
        {
            context.SendTo(whisper, context.Request, "secret");
            context.Reject("not now");
        });
        runtime.Attach(bridge);

        runtime.ExecuteHostCommand(1, Packet(command, 2));

        Assert.Empty(bridge.TargetedEvents);
    }

    [Fact]
    public void APlayerSetsOnlyTheirOwnValue()
    {
        var client = OwnedStatePair(isHost: false);
        var host = OwnedStatePair(isHost: true);
        host.Bridge.RemotePlayers.Add(Guest);

        client.Status.SetMine(new Move { Steps = 4 });
        var result = host.Runtime.ExecuteHostCommand(Guest.Id, Assert.Single(client.Bridge.SentCommands));

        Assert.True(result.Committed);
        Assert.Equal(4, host.Status.GetForPlayer(Guest.Id)?.Steps);
        Assert.False(host.Status.TryGetForPlayer(1, out _));
        Assert.Equal(new[] { Guest.Id }, host.Status.PlayerValues.Keys);
        Assert.Equal(Guest.Id, Assert.Single(host.Runtime.SnapshotFor(OwnedExtensionId)).ScopePlayerId);
    }

    [Fact]
    public void TheHostRefusesAValueItsCheckRejects()
    {
        var client = OwnedStatePair(isHost: false);
        var host = OwnedStatePair(isHost: true);
        host.Bridge.RemotePlayers.Add(Guest);

        client.Status.SetMine(new Move { Steps = 99 });
        var result = host.Runtime.ExecuteHostCommand(Guest.Id, Assert.Single(client.Bridge.SentCommands));

        Assert.Equal(CommandStatus.Rejected, result.Status);
        Assert.Equal("Too many steps.", result.Reason);
        Assert.Empty(host.Status.PlayerValues);
        Assert.Empty(host.Bridge.States);
    }

    [Fact]
    public void AValueTheCheckThrowsOnIsRefusedWithoutSwitchingTheModOff()
    {
        var client = OwnedStatePair(isHost: false);
        var host = OwnedStatePair(isHost: true);
        host.Bridge.RemotePlayers.Add(Guest);

        for (int i = 0; i < 3; i++)
        {
            client.Status.SetMine(new Move { Steps = -1 });
            var refused = host.Runtime.ExecuteHostCommand(Guest.Id, client.Bridge.SentCommands.Last());
            Assert.Equal(CommandStatus.Rejected, refused.Status);
        }
        client.Status.SetMine(new Move { Steps = 2 });

        Assert.True(host.Runtime.ExecuteHostCommand(Guest.Id, client.Bridge.SentCommands.Last()).Committed);
        Assert.Equal(3, host.Bridge.Failures.Count);
        Assert.All(host.Bridge.Failures, failure => Assert.Contains("No steps back.", failure));
    }

    [Fact]
    public void RemoveMineClearsTheValue()
    {
        var host = OwnedStatePair(isHost: true);

        host.Status.SetMine(new Move { Steps = 3 });
        Assert.Equal(3, host.Status.GetForPlayer(1)?.Steps);
        CommandResult? answer = null;
        host.Status.RemoveMine(result => answer = result);

        Assert.True(answer?.Committed);
        Assert.False(host.Status.TryGetForPlayer(1, out _));
        Assert.True(host.Bridge.States.Last().Removed);
        Assert.Empty(host.Runtime.SnapshotFor(OwnedExtensionId));
    }

    [Fact]
    public void AnUnknownSenderCannotWriteTheGlobalValue()
    {
        var client = OwnedStatePair(isHost: false);
        var host = OwnedStatePair(isHost: true);

        client.Status.SetMine(new Move { Steps = 1 });
        var result = host.Runtime.ExecuteHostCommand(9, Assert.Single(client.Bridge.SentCommands));

        Assert.Equal(CommandStatus.Rejected, result.Status);
        Assert.False(host.Status.TryGetForPlayer(0, out _));
        Assert.Empty(host.Runtime.SnapshotFor(OwnedExtensionId));
    }

    [Fact]
    public void AWriteThatIsNotAnOwnedValueIsMalformed()
    {
        var client = OwnedStatePair(isHost: false);
        var host = OwnedStatePair(isHost: true);
        host.Bridge.RemotePlayers.Add(Guest);
        client.Status.SetMine(new Move { Steps = 1 });
        var packet = Assert.Single(client.Bridge.SentCommands);

        foreach (var payload in new[] { Array.Empty<byte>(), new byte[] { 7 }, new byte[] { 1, 0 }, "\0null"u8.ToArray() })
        {
            packet.Payload = payload;
            Assert.Equal("Malformed request.", host.Runtime.ExecuteHostCommand(Guest.Id, packet).Reason);
        }
        client.Status.SetMine(new Move { Steps = 2 });

        Assert.True(host.Runtime.ExecuteHostCommand(Guest.Id, client.Bridge.SentCommands.Last()).Committed);
    }

    [Fact]
    public void SetMineRefusesANullValueBeforeSending()
    {
        var client = OwnedStatePair(isHost: false);
        CommandResult? answer = null;

        client.Status.SetMine(null, result => answer = result);
        client.Runtime.Tick();

        Assert.Equal(CommandStatus.Failed, answer?.Status);
        Assert.Empty(client.Bridge.SentCommands);
    }

    [Fact]
    public void AnOwnedStateTakesItsIdInTheStateNamespaceOnly()
    {
        var runtime = new ExtensionRuntime();
        var extension = runtime.Register(new ExtensionRegistration("com.example.owned-ids", new Version(1, 0, 0)));
        extension.RegisterOwnedState<int>("status");

        Assert.Throws<InvalidOperationException>(() => extension.RegisterState<int>("status"));
        Assert.Throws<ArgumentException>(() => extension.RegisterCommand<int>("owned:status", _ => { }));
        extension.RegisterCommand<int>("status", _ => { });
    }

    [Fact]
    public void TheLocalPoseIsTheClimberThemselves()
    {
        var runtime = HostRuntime(out var bridge);
        var game = new FakeGame { LocalPose = (new Vector3(1, 2, 3), 45f) };
        bridge.Presences[1] = new PlayerPresence(1, PlayerActivity.InGame, "03_Chimney");
        runtime.Attach(bridge);
        runtime.AttachGame(game);

        Assert.True(runtime.TryGetPlayerPose(1, out var pose));
        Assert.Equal(new Vector3(1, 2, 3), pose.Position);
        Assert.Equal(45f, pose.YawDegrees);
        Assert.True(pose.FromBody);
        Assert.False(OnAnotherThread(() => runtime.TryGetPlayerPose(1, out _)));
    }

    [Fact]
    public void ARemotePoseFollowsTheBodyThisGameDraws()
    {
        var runtime = HostRuntime(out var bridge);
        var game = new FakeGame();
        bridge.RemotePlayers.Add(Guest);
        bridge.Presences[Guest.Id] = new PlayerPresence(Guest.Id, PlayerActivity.InGame, "03_Chimney");
        bridge.SentPoses[Guest.Id] = (new Vector3(10, 0, 0), 90f);
        game.Bodies[Guest.Id] = new Vector3(10.4f, 0, 0);
        runtime.Attach(bridge);
        runtime.AttachGame(game);

        Assert.True(runtime.TryGetPlayerPose(Guest.Id, out var drawn));
        Assert.Equal(new Vector3(10.4f, 0, 0), drawn.Position);
        Assert.Equal(90f, drawn.YawDegrees);
        Assert.True(drawn.FromBody);

        game.Bodies.Clear();
        Assert.True(runtime.TryGetPlayerPose(Guest.Id, out var sent));
        Assert.Equal(new Vector3(10, 0, 0), sent.Position);
        Assert.False(sent.FromBody);
    }

    [Fact]
    public void OnlyAPlayerInGameInThisSessionHasAPose()
    {
        var runtime = HostRuntime(out var bridge);
        var game = new FakeGame { LocalPose = (Vector3.Zero, 0f) };
        bridge.RemotePlayers.Add(Guest);
        bridge.SentPoses[Guest.Id] = (Vector3.Zero, 0f);
        bridge.SentPoses[9] = (Vector3.Zero, 0f);
        bridge.Presences[1] = new PlayerPresence(1, PlayerActivity.InMenu, "MainMenu");
        bridge.Presences[Guest.Id] = new PlayerPresence(Guest.Id, PlayerActivity.Loading, "LoadingScreen");
        bridge.Presences[9] = new PlayerPresence(9, PlayerActivity.InGame, "03_Chimney");
        runtime.Attach(bridge);
        runtime.AttachGame(game);

        Assert.False(runtime.TryGetPlayerPose(1, out _));
        Assert.False(runtime.TryGetPlayerPose(Guest.Id, out _));
        Assert.False(runtime.TryGetPlayerPose(9, out _));
        bridge.Presences[Guest.Id] = new PlayerPresence(Guest.Id, PlayerActivity.InGame, "03_Chimney");
        Assert.True(runtime.TryGetPlayerPose(Guest.Id, out _));
    }

    [Fact]
    public void TheLobbyIsReadOnlyWhileConnected()
    {
        var runtime = HostRuntime(out var bridge);
        bridge.Lobby = new LobbyInfo("K7Q2", LobbyMode.FreeSolo, "Free solo", LobbyWorld.Kami, 8, isPublic: false);

        Assert.False(runtime.TryGetLobby(out _));
        runtime.Attach(bridge);

        Assert.True(runtime.TryGetLobby(out var lobby));
        Assert.Equal("K7Q2", lobby.RoomCode);
        Assert.Equal(LobbyMode.FreeSolo, lobby.Mode);
        Assert.Equal(8, lobby.MaxPlayers);
    }

    [Fact]
    public void TheLobbyPanelOpensThroughTheGameOnly()
    {
        var runtime = new ExtensionRuntime();
        Assert.False(runtime.TryOpenLobbyPanel());

        var game = new FakeGame { PanelOpens = true };
        runtime.AttachGame(game);

        Assert.True(runtime.TryOpenLobbyPanel());
        Assert.True(runtime.IsLobbyPanelOpen);
        Assert.False(OnAnotherThread(runtime.TryOpenLobbyPanel));
    }

    [Fact]
    public void APresenceChangeIsReportedOnce()
    {
        var runtime = HostRuntime(out var bridge);
        var reported = new List<PlayerPresence>();
        runtime.PlayerPresenceChanged += reported.Add;
        runtime.Attach(bridge);
        bridge.Presences[1] = new PlayerPresence(1, PlayerActivity.InGame, "02_Crag");

        runtime.ObservePresence(1);
        runtime.ObservePresence(1);
        bridge.Presences[1] = new PlayerPresence(1, PlayerActivity.InGame, "05_CableCar");
        runtime.ObservePresence(1);
        runtime.ObservePresence(9);

        Assert.Equal(new[] { "02_Crag", "05_CableCar" }, reported.Select(presence => presence.SceneName));
        runtime.NotifyPlayerLeft(new MultiplayerPlayer(1, "Host", isLocal: true, isHost: true));
        runtime.ObservePresence(1);
        Assert.Equal(3, reported.Count);
    }

    private const string ScreenExtensionId = "com.example.screen";

    private static (MultiplayerExtension Extension, FakeBridge Bridge, FakeGame Game) ScreenSession(bool isHost = true)
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost);
        var game = new FakeGame();
        var extension = runtime.Register(new ExtensionRegistration(ScreenExtensionId, new Version(1, 0, 0)));
        runtime.Attach(bridge);
        runtime.AttachGame(game);
        bridge.Presences[1] = new PlayerPresence(1, PlayerActivity.InGame, "03_Chimney");
        return (extension, bridge, game);
    }

    [Fact]
    public void AModWritesOneBoundedLineInTheChat()
    {
        var (extension, _, game) = ScreenSession();

        extension.AddChatLine("Round\n2\u202E starts" + new string('!', 500));
        extension.AddChatLine(" \r\n\u200B ");

        var line = Assert.Single(game.ChatLines);
        Assert.StartsWith("Round 2 starts!", line);
        Assert.Equal(ExtensionRuntime.MaxChatLineLength, line.Length);
    }

    [Fact]
    public void AModChatCommandRunsWithTheTextAfterItsName()
    {
        var (extension, _, game) = ScreenSession();
        var received = new List<string>();

        using (extension.RegisterChatCommand("/Score", "/score <player>", "Shows a\nscore.", received.Add))
        {
            var command = game.Commands["score"];
            Assert.Equal("/score <player>", command.Usage);
            Assert.Equal("Shows a score.", command.Description);
            command.Run("Guest");
        }

        Assert.Equal(new[] { "Guest" }, received);
        Assert.Empty(game.Commands);
    }

    [Fact]
    public void AChatCommandThatFailsSaysSoInTheChat()
    {
        var (extension, bridge, game) = ScreenSession();
        extension.RegisterChatCommand("boom", "", "", _ => throw new InvalidOperationException("broken"));

        var command = game.Commands["boom"];
        command.Run("");

        Assert.Equal("/boom", command.Usage);
        Assert.Equal(new[] { "/boom failed." }, game.ChatLines);
        Assert.Contains("broken", Assert.Single(bridge.Failures));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("two words")]
    [InlineData("score.total")]
    [InlineData("a-name-that-is-longer-than-32-chars")]
    public void AChatCommandNeedsAPlainName(string name)
    {
        var (extension, _, game) = ScreenSession();

        Assert.Throws<ArgumentException>(() => extension.RegisterChatCommand(name, "", "", _ => { }));
        Assert.Empty(game.Commands);
    }

    [Fact]
    public void ChatCommandsWaitForCairnMPToStart()
    {
        var runtime = new ExtensionRuntime();
        var extension = runtime.Register(new ExtensionRegistration(ScreenExtensionId, new Version(1, 0, 0)));

        Assert.Throws<InvalidOperationException>(() => extension.RegisterChatCommand("score", "", "", _ => { }));
    }

    [Fact]
    public void AModMessageKeepsToItsOwnId()
    {
        var (extension, _, game) = ScreenSession();

        extension.ShowMessage("score", "3 tops\nso far", 5f);
        Assert.Equal("3 tops so far", game.HudMessages[ScreenExtensionId + ":score"]);

        extension.HideMessage("score");
        Assert.Empty(game.HudMessages);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void AMessageStaysAFiniteTime(float seconds)
    {
        var (extension, _, game) = ScreenSession();

        Assert.Throws<ArgumentOutOfRangeException>(() => extension.ShowMessage("score", "3 tops", seconds));
        Assert.Empty(game.HudMessages);
    }

    [Fact]
    public void AMessageNeedsTextAndAnId()
    {
        var (extension, _, game) = ScreenSession();

        Assert.Throws<ArgumentException>(() => extension.ShowMessage("score", "\u200B\n", 5f));
        Assert.Throws<ArgumentException>(() => extension.ShowMessage("Score!", "3 tops", 5f));
        Assert.Empty(game.HudMessages);
    }

    [Fact]
    public void TheChatAndTheHudAreForTheGameThread()
    {
        var (extension, _, game) = ScreenSession();

        Assert.IsType<InvalidOperationException>(ThrownOnAnotherThread(() => extension.AddChatLine("hi")));
        Assert.IsType<InvalidOperationException>(ThrownOnAnotherThread(() => extension.ShowMessage("score", "hi", 1f)));
        Assert.Empty(game.ChatLines);
        Assert.Empty(game.HudMessages);
    }

    [Fact]
    public void TheHostMovesAPlayerInGame()
    {
        var (extension, bridge, game) = ScreenSession();
        bridge.RemotePlayers.Add(Guest);
        bridge.Presences[Guest.Id] = new PlayerPresence(Guest.Id, PlayerActivity.InGame, "03_Chimney");
        var start = new Vector3(10, 20, 30);

        Assert.True(extension.TeleportPlayer(Guest.Id, start, 90f));
        Assert.True(extension.TeleportPlayer(1, start, 90f));

        Assert.Equal((Guest.Id, start, 90f), Assert.Single(bridge.Teleports));
        Assert.Equal(start, Assert.Single(game.LocalTeleports));
    }

    [Fact]
    public void ATeleportIsRefusedOffTheHostOrOutsideTheGame()
    {
        var (client, _, clientGame) = ScreenSession(isHost: false);
        Assert.False(client.TeleportPlayer(1, Vector3.Zero, 0f));
        Assert.Empty(clientGame.LocalTeleports);

        var (extension, bridge, game) = ScreenSession();
        bridge.RemotePlayers.Add(Guest);
        bridge.Presences[Guest.Id] = new PlayerPresence(Guest.Id, PlayerActivity.Loading, "LoadingScreen");

        Assert.False(extension.TeleportPlayer(Guest.Id, Vector3.Zero, 0f));
        Assert.False(extension.TeleportPlayer(9, Vector3.Zero, 0f));
        Assert.False(extension.TeleportPlayer(1, new Vector3(float.NaN, 0, 0), 0f));
        Assert.False(extension.TeleportPlayer(1, new Vector3(1e6f, 0, 0), 0f));
        Assert.False(OnAnotherThread(() => extension.TeleportPlayer(1, Vector3.Zero, 0f)));
        Assert.Empty(bridge.Teleports);
        Assert.Empty(game.LocalTeleports);
    }

    private static Exception ThrownOnAnotherThread(Action act)
    {
        Exception thrown = null;
        var thread = new Thread(() =>
        {
            try { act(); }
            catch (Exception ex) { thrown = ex; }
        });
        thread.Start();
        thread.Join();
        return thrown;
    }

    private static bool OnAnotherThread(Func<bool> read)
    {
        bool result = false;
        var thread = new Thread(() => result = read());
        thread.Start();
        thread.Join();
        return result;
    }

    private sealed class FakeGame : IExtensionGameBridge
    {
        public (Vector3 Position, float Yaw)? LocalPose { get; set; }
        public Dictionary<int, Vector3> Bodies { get; } = new();
        public bool PanelOpens { get; set; }
        public bool IsLobbyPanelOpen { get; private set; }

        public bool TryGetLocalPose(out Vector3 position, out float yawDegrees)
        {
            (position, yawDegrees) = LocalPose.GetValueOrDefault();
            return LocalPose.HasValue;
        }

        public bool TryGetRemoteBodyPosition(int playerId, out Vector3 position)
            => Bodies.TryGetValue(playerId, out position);

        public bool TryOpenLobbyPanel() => IsLobbyPanelOpen = PanelOpens;

        public List<string> ChatLines { get; } = new();
        public Dictionary<string, (string Usage, string Description, Action<string> Run)> Commands { get; } = new();
        public Dictionary<string, string> HudMessages { get; } = new();
        public bool LocalTeleportWorks { get; set; } = true;
        public List<Vector3> LocalTeleports { get; } = new();

        public void AddChatLine(string text) => ChatLines.Add(text);

        public IDisposable AddChatCommand(string name, string usage, string description, Action<string> run)
        {
            if (!Commands.TryAdd(name, (usage, description, run)))
                throw new InvalidOperationException($"/{name} is already registered.");
            return new Removal(() => Commands.Remove(name));
        }

        public void ShowHudMessage(string id, string text, float seconds) => HudMessages[id] = text;
        public void HideHudMessage(string id) => HudMessages.Remove(id);

        public bool TryTeleportLocalPlayer(Vector3 position, float yawDegrees)
        {
            if (LocalTeleportWorks) LocalTeleports.Add(position);
            return LocalTeleportWorks;
        }

        private sealed class Removal(Action remove) : IDisposable
        {
            public void Dispose() => remove();
        }
    }

    private const string OwnedExtensionId = "com.example.owned";
    private static readonly MultiplayerPlayer Guest = new(2, "Guest", isLocal: false, isHost: false);

    /// <summary>One side of a session with an owned state that refuses more than 10 steps.</summary>
    private static (ExtensionRuntime Runtime, FakeBridge Bridge, OwnedState<Move> Status) OwnedStatePair(bool isHost)
    {
        var runtime = new ExtensionRuntime();
        var bridge = new FakeBridge(isHost);
        var extension = runtime.Register(new ExtensionRegistration(OwnedExtensionId, new Version(1, 0, 0)));
        var status = extension.RegisterOwnedState<Move>("status",
            (_, move) => move.Steps < 0 ? throw new InvalidOperationException("No steps back.")
                : move.Steps > 10 ? "Too many steps." : null);
        runtime.Attach(bridge);
        return (runtime, bridge, status);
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
        public IReadOnlyList<MultiplayerPlayer> Players => RemotePlayers.Prepend(LocalPlayer).ToArray();
        public List<MultiplayerPlayer> RemotePlayers { get; } = new();
        public List<ServerExtensionEvent> Events { get; } = new();
        public List<(int PlayerId, ServerExtensionEvent Event)> TargetedEvents { get; } = new();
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

        public Dictionary<int, (Vector3 Position, float Yaw)> SentPoses { get; } = new();

        public bool TryGetSentPose(int playerId, out Vector3 position, out float yawDegrees)
        {
            var found = SentPoses.TryGetValue(playerId, out var sent);
            (position, yawDegrees) = sent;
            return found;
        }

        public LobbyInfo? Lobby { get; set; }

        public bool TryGetLobby(out LobbyInfo lobby)
        {
            lobby = Lobby.GetValueOrDefault();
            return Lobby.HasValue;
        }

        public bool ExtensionsEnabled { get; set; } = true;
        public bool IsExtensionEnabled(string extensionId, int playerId) => ExtensionsEnabled;
        public void SendCommand(ClientExtensionCommand command) => SentCommands.Add(command);
        public bool Backlogged { get; set; }
        public bool IsBacklogged(string extensionId) => Backlogged;
        public List<(string StreamId, byte[] Payload)> Streams { get; } = new();
        public void SendStream(string extensionId, string streamId, byte[] payload) => Streams.Add((streamId, payload));
        public void BroadcastEvent(ServerExtensionEvent multiplayerEvent, string extensionId) => Events.Add(multiplayerEvent);
        public void SendEvent(ServerExtensionEvent multiplayerEvent, string extensionId, int playerId)
            => TargetedEvents.Add((playerId, multiplayerEvent));
        public List<(int PlayerId, Vector3 Position, float Yaw)> Teleports { get; } = new();
        public bool SendTeleport(int playerId, Vector3 position, float yawDegrees)
        {
            Teleports.Add((playerId, position, yawDegrees));
            return true;
        }
        public List<string> Failures { get; } = new();
        public void BroadcastState(ServerExtensionState state, string extensionId) => States.Add(state);
        public void ReportExtensionFailure(string extensionId, string message) => Failures.Add(message);
    }
}
