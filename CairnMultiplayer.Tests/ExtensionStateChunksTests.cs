#nullable enable

using System;
using System.Linq;
using CairnMultiplayer.Shared;
using CairnMultiplayer.Shared.Extensions;
using Xunit;

namespace CairnMultiplayerShared.Tests;

public sealed class ExtensionStateChunksTests
{
    [Fact]
    public void OnlyStatesAboveOnePacketAreChunked()
    {
        Assert.False(ExtensionStateChunks.NeedsChunks(State(Protocol.MaxExtensionPayloadBytes)));
        Assert.True(ExtensionStateChunks.NeedsChunks(State(Protocol.MaxExtensionPayloadBytes + 1)));
        Assert.False(ExtensionStateChunks.NeedsChunks(new ServerExtensionState { Removed = true }));
    }

    [Fact]
    public void ChunksCoverTheStateInOrder()
    {
        var state = State(40_000);

        var chunks = ExtensionStateChunks.Split(state);

        Assert.Equal(new[] { 0, 16_384, 32_768 }, chunks.Select(chunk => chunk.Offset));
        Assert.Equal(new[] { 16_384, 16_384, 7_232 }, chunks.Select(chunk => chunk.Data.Length));
        Assert.All(chunks, chunk => Assert.Equal(40_000, chunk.TotalLength));
        Assert.All(chunks, chunk => Assert.Equal(state.Revision, chunk.Revision));
    }

    [Fact]
    public void SplitRefusesAStateAboveTheLimit()
        => Assert.Throws<ArgumentException>(() => ExtensionStateChunks.Split(State(Protocol.MaxExtensionStateBytes + 1)));

    [Fact]
    public void AssemblerRebuildsTheLargestState()
    {
        var state = State(Protocol.MaxExtensionStateBytes);
        var assembler = new ExtensionStateAssembler();
        var chunks = ExtensionStateChunks.Split(state);

        foreach (var chunk in chunks.Take(chunks.Length - 1))
            Assert.Equal(StateChunkOutcome.Pending, assembler.Add(chunk, out _, out _));
        var outcome = assembler.Add(chunks[^1], out var completed, out _);

        Assert.Equal(StateChunkOutcome.Completed, outcome);
        Assert.Equal(state.Payload, completed.Payload);
        Assert.Equal(state.Revision, completed.Revision);
        Assert.Equal(state.ScopePlayerId, completed.ScopePlayerId);
        Assert.Equal("layout", completed.StateId);
    }

    [Fact]
    public void AChunkOutOfSequenceDropsThePartialState()
    {
        var assembler = new ExtensionStateAssembler();
        var chunks = ExtensionStateChunks.Split(State(40_000));
        assembler.Add(chunks[0], out _, out _);

        var skipped = assembler.Add(chunks[2], out _, out var reason);
        var afterDrop = assembler.Add(chunks[1], out _, out _);

        Assert.Equal(StateChunkOutcome.Dropped, skipped);
        Assert.Contains("out of sequence", reason);
        Assert.Equal(StateChunkOutcome.Dropped, afterDrop);
    }

    [Fact]
    public void ANewRevisionRestartsTheState()
    {
        var assembler = new ExtensionStateAssembler();
        var older = ExtensionStateChunks.Split(State(40_000, revision: 1));
        var newer = ExtensionStateChunks.Split(State(20_000, revision: 2));
        assembler.Add(older[0], out _, out _);

        assembler.Add(newer[0], out _, out _);
        var outcome = assembler.Add(newer[1], out var completed, out _);

        Assert.Equal(StateChunkOutcome.Completed, outcome);
        Assert.Equal(2UL, completed.Revision);
        Assert.Equal(20_000, completed.Payload.Length);
    }

    [Fact]
    public void ADiscardedStateNoLongerAcceptsItsChunks()
    {
        var assembler = new ExtensionStateAssembler();
        var chunks = ExtensionStateChunks.Split(State(40_000));
        assembler.Add(chunks[0], out _, out _);

        assembler.Discard("com.example.gym", "layout", 3);

        Assert.Equal(StateChunkOutcome.Dropped, assembler.Add(chunks[1], out _, out _));
    }

    [Fact]
    public void UnfinishedStatesAreBoundedInMemory()
    {
        var assembler = new ExtensionStateAssembler();
        int fits = ExtensionStateAssembler.MaxPendingBytes / Protocol.MaxExtensionStateBytes;
        for (int scope = 0; scope < fits; scope++)
            Assert.Equal(StateChunkOutcome.Pending,
                assembler.Add(ExtensionStateChunks.Split(State(Protocol.MaxExtensionStateBytes, scope: scope))[0], out _, out _));

        var overflow = assembler.Add(
            ExtensionStateChunks.Split(State(Protocol.MaxExtensionStateBytes, scope: fits))[0], out _, out var reason);

        Assert.Equal(StateChunkOutcome.Dropped, overflow);
        Assert.Contains("unfinished", reason);
    }

    [Fact]
    public void AnIllegalChunkIsDropped()
    {
        var assembler = new ExtensionStateAssembler();
        var chunk = new ServerExtensionStateChunk
        {
            ExtensionId = "com.example.gym",
            StateId = "layout",
            TotalLength = 10,
            Offset = 5,
            Data = new byte[6],
        };

        Assert.Equal(StateChunkOutcome.Dropped, assembler.Add(chunk, out _, out _));
    }

    private static ServerExtensionState State(int length, ulong revision = 9, int scope = 3)
    {
        var payload = new byte[length];
        new Random(length).NextBytes(payload);
        return new ServerExtensionState
        {
            ExtensionId = "com.example.gym",
            StateId = "layout",
            ScopePlayerId = scope,
            Revision = revision,
            Payload = payload,
        };
    }
}
