using System;
using System.Collections.Generic;
using System.Numerics;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class GhostPitonSyncTests
{
    private const int Owner = 3;
    private static readonly IntPtr Lifeline = new(1000);
    private static readonly IntPtr RebuiltLifeline = new(2000);
    private static readonly Vector3 Near = new(1, 0, 0), Far = new(40, 0, 0);

    [Fact]
    public void TheHostsPitonOnTheOwnersRopeIsCreatedOnceTheRulesAreOn()
    {
        var sync = Started(spawn: false);
        sync.Know(Piton(7, Near));
        Assert.Empty(sync.Reconcile(Placed(), null, acceptOwn: false, 0).Spawn);

        sync.SpawnReplicas = true;
        var spawn = Assert.Single(sync.Reconcile(Placed(), null, acceptOwn: false, 0.1).Spawn);
        Assert.False(spawn.Own);
        Assert.Equal(7u, spawn.Id);

        sync.Spawned(spawn.Own, spawn.Id, new IntPtr(70));
        Assert.True(sync.Reconcile(Placed((70, Near)), null, acceptOwn: false, 0.2).IsEmpty);
        Assert.True(sync.Tracks(new IntPtr(70)));
    }

    [Fact]
    public void APitonPlacedWhileTiedBehindIsAnnouncedUnderAnIdNoOtherLifelineUses()
    {
        var ids = new LocalPitonIds();
        var own = new PitonSync(ids);
        own.OnLifeline(new IntPtr(500), 0);
        var ownId = Assert.Single(own.Reconcile(Placed((5, Far)), null, PitonSync.SettleSeconds + 0.1).Announce).LocalId;

        var sync = new GhostPitonSync(Owner, ids);
        sync.OnLifeline(Lifeline);
        var announced = Assert.Single(sync.Reconcile(Placed((10, Near)), null, acceptOwn: true, 0).Announce);

        Assert.NotEqual(ownId, announced.LocalId);
        Assert.Equal(new IntPtr(10), announced.Pointer);
        Assert.Equal(new[] { announced.LocalId }, sync.Reconcile(Placed(), null, acceptOwn: true, 0.1).Removed);
    }

    [Fact]
    public void APitonOfUnknownOriginIsLeftAloneWhenThisClimberIsNotTiedBehind()
    {
        var sync = Started();

        var actions = sync.Reconcile(Placed((10, Near)), null, acceptOwn: false, 0);

        Assert.True(actions.IsEmpty);
        Assert.True(sync.Tracks(new IntPtr(10)));
        Assert.True(sync.Reconcile(Placed(), null, acceptOwn: false, 0.1).IsEmpty);
    }

    [Fact]
    public void OurPitonLeavingTheGhostIsWithdrawnButOneAnotherClimberTookIsOnlyStripped()
    {
        var sync = Started();
        var first = sync.Reconcile(Placed((10, Near)), null, acceptOwn: true, 0).Announce[0].LocalId;
        var second = sync.Reconcile(Placed((10, Near), (11, Far)), null, acceptOwn: true, 0.1).Announce[0].LocalId;

        Assert.Equal(new[] { first }, sync.Reconcile(Placed((11, Far)), null, acceptOwn: true, 0.2).Removed);

        sync.TakenByOther(second);
        Assert.Equal(new[] { new IntPtr(11) }, sync.Reconcile(Placed((11, Far)), null, acceptOwn: true, 0.3).Strip);
        Assert.True(sync.Reconcile(Placed(), null, acceptOwn: true, 0.4).IsEmpty);
    }

    [Fact]
    public void SomeoneElsesPitonIsRecoveredOnlyWhenThisClimberTookIt()
    {
        var sync = Started();
        sync.Know(Piton(7, Near));
        sync.Know(Piton(8, Far));
        foreach (var (own, id, _) in sync.Reconcile(Placed(), null, acceptOwn: false, 0).Spawn)
            sync.Spawned(own, id, new IntPtr((int)id * 10));
        sync.Reconcile(Placed((70, Near), (80, Far)), Vector3.Zero, acceptOwn: false, 0.1);

        sync.MarkTaken(new IntPtr(70));
        var actions = sync.Reconcile(Placed(), Vector3.Zero, acceptOwn: false, 0.2);

        Assert.Equal(new[] { 7u }, actions.Recovered);
        Assert.Empty(actions.Removed);
        Assert.Empty(actions.Spawn);
    }

    [Fact]
    public void ARebuiltGhostGetsEveryPitonBackIncludingOurs()
    {
        var sync = Started();
        sync.Know(Piton(7, Far));
        var spawn = Assert.Single(sync.Reconcile(Placed(), null, acceptOwn: true, 0).Spawn);
        sync.Spawned(spawn.Own, spawn.Id, new IntPtr(70));
        var announced = sync.Reconcile(Placed((70, Far), (10, Near)), null, acceptOwn: true, 0.1).Announce[0];
        sync.RecordOwn(announced.LocalId, new ServerPitonPlaced
        {
            SourcePitonId = announced.LocalId, PosX = Near.X, RotW = 1, Quality = 1, PitonHp = 100, ItemId = 5,
            RopeOwnerId = Owner,
        });

        var live = new List<IntPtr>();
        sync.CopyLivePointers(live);
        Assert.Equal(2, live.Count);

        sync.ForgetLifeline();
        sync.CopyLivePointers(live);
        Assert.Empty(live);

        sync.OnLifeline(RebuiltLifeline);
        var again = sync.Reconcile(Placed(), null, acceptOwn: true, 1);
        Assert.Equal(2, again.Spawn.Count);
        Assert.Contains(again.Spawn, entry => entry.Own && entry.Id == announced.LocalId && entry.Placed.ItemId == 5);
        Assert.Contains(again.Spawn, entry => !entry.Own && entry.Id == 7u);
        Assert.Empty(again.Removed);
        Assert.Empty(again.Announce);
    }

    [Fact]
    public void ARebuiltPitonTheSpawnCouldNotNameIsClaimedByPlaceAndNotAnnounced()
    {
        var sync = Started();
        sync.Know(Piton(7, Near));
        sync.Reconcile(Placed(), null, acceptOwn: true, 0);

        var actions = sync.Reconcile(Placed((70, Near + new Vector3(0.01f, 0, 0))), null, acceptOwn: true, 0.1);

        Assert.Empty(actions.Announce);
        var live = new List<IntPtr>();
        sync.CopyLivePointers(live);
        Assert.Equal(new[] { new IntPtr(70) }, live);
    }

    [Fact]
    public void TheBookStopsAtTheRemotePitonCap()
    {
        var sync = Started(spawn: false);
        for (uint id = 1; id <= PitonSync.MaxRemotePitons + 5; id++) sync.Know(Piton(id, Far));

        Assert.Equal(PitonSync.MaxRemotePitons, sync.Count);
    }

    private static GhostPitonSync Started(bool spawn = true)
    {
        var sync = new GhostPitonSync(Owner, new LocalPitonIds()) { SpawnReplicas = spawn };
        sync.OnLifeline(Lifeline);
        return sync;
    }

    private static List<PlacedPiton> Placed(params (int Pointer, Vector3 Position)[] pitons)
    {
        var placed = new List<PlacedPiton>();
        foreach (var (pointer, position) in pitons) placed.Add(new PlacedPiton(new IntPtr(pointer), position));
        return placed;
    }

    private static ServerPitonPlaced Piton(uint id, Vector3 at)
        => new()
        {
            FromPlayerId = 2, PitonId = id, SourcePitonId = id, PosX = at.X, PosY = at.Y, PosZ = at.Z,
            RotW = 1, Quality = 1, PitonHp = 100, ItemId = 5, RopeOwnerId = Owner,
        };
}
