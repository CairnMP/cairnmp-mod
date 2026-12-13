using System;
using System.Collections.Generic;
using System.Numerics;
using CairnMultiplayer.Shared;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>What the native side has to carry out on a ghost's lifeline after a reconcile.</summary>
internal sealed class GhostPitonActions
{
    /// <summary>Pitons this climber just placed on the ghost's rope, to announce under a fresh local id.</summary>
    internal readonly List<(uint LocalId, IntPtr Pointer)> Announce = new();

    /// <summary>Pitons of ours that left this lifeline: the host withdraws them for everyone.</summary>
    internal readonly List<uint> Removed = new();

    /// <summary>Someone else's piton that this climber took up, by the host's id.</summary>
    internal readonly List<uint> Recovered = new();

    /// <summary>Pitons to create on this lifeline: the host's, and ours from before the ghost was rebuilt.</summary>
    internal readonly List<(bool Own, uint Id, ServerPitonPlaced Placed)> Spawn = new();

    /// <summary>Pitons another climber took, or the host withdrew. Every pointer here is on the lifeline this frame.</summary>
    internal readonly List<IntPtr> Strip = new();

    internal bool IsEmpty => Announce.Count == 0 && Removed.Count == 0 && Recovered.Count == 0
                             && Spawn.Count == 0 && Strip.Count == 0;

    internal void Clear()
    {
        Announce.Clear();
        Removed.Clear();
        Recovered.Clear();
        Spawn.Clear();
        Strip.Clear();
    }
}

/// <summary>
/// The pitons on one remote climber's lifeline, as this client shows it on their ghost.
/// That lifeline carries their rope. The host's pitons for that rope are created here,
/// and a piton this climber places while tied behind them lands here too, through the
/// lifeline redirect, and is announced under their rope. Cairn saves only the local
/// climber's lifeline, so nothing here is written to a save, and a rebuilt ghost gets
/// every piton back from this book.
/// </summary>
internal sealed class GhostPitonSync
{
    private enum State { Pending, Spawning, Live, Abandoned, Withdrawn }

    private sealed class Entry
    {
        internal ServerPitonPlaced Placed;
        internal State State;
        internal IntPtr Pointer;
        internal double RetryAt;
        internal Vector3 Position => new(Placed.PosX, Placed.PosY, Placed.PosZ);
    }

    private readonly Dictionary<uint, Entry> _remote = new();
    private readonly Dictionary<uint, Entry> _own = new();
    private readonly Dictionary<IntPtr, (bool Own, uint Id)> _byPointer = new();
    private readonly HashSet<IntPtr> _foreign = new();
    private readonly HashSet<uint> _markedTaken = new();
    private readonly HashSet<IntPtr> _current = new();
    private readonly List<IntPtr> _gone = new();
    private readonly List<uint> _drop = new();
    private readonly GhostPitonActions _actions = new();
    private readonly LocalPitonIds _ids;
    private IntPtr _lifeline;
    private double _lastReconcileAt = double.NegativeInfinity;

    internal GhostPitonSync(int ropeOwnerId, LocalPitonIds ids)
    {
        RopeOwnerId = ropeOwnerId;
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        TracksPointer = Tracks;
    }

    /// <summary><see cref="Tracks"/>, made once so the frame's scan does not allocate it.</summary>
    internal Func<IntPtr, bool> TracksPointer { get; }

    /// <summary>The remote climber whose lifeline this is.</summary>
    internal int RopeOwnerId { get; }

    /// <summary>Known pitons stay pending until this is on: a tie since camp turns it on.</summary>
    internal bool SpawnReplicas { get; set; } = true;

    internal int Count => _remote.Count + _own.Count;

    /// <summary>A rebuilt ghost has a new lifeline. Every piton on the old one is created again.</summary>
    internal void OnLifeline(IntPtr lifeline)
    {
        if (lifeline == IntPtr.Zero || lifeline == _lifeline) return;
        ForgetLifeline();
        _lifeline = lifeline;
    }

    private void Rebuild(Dictionary<uint, Entry> entries)
    {
        _drop.Clear();
        foreach (var pair in entries)
        {
            var entry = pair.Value;
            entry.Pointer = IntPtr.Zero;
            entry.RetryAt = 0;
            if (entry.State == State.Withdrawn) _drop.Add(pair.Key);
            else if (entry.State is State.Live or State.Spawning) entry.State = State.Pending;
        }

        foreach (var id in _drop) entries.Remove(id);
    }

    /// <summary>
    /// The ghost is about to be destroyed, and its pitons with it. Every piton is created
    /// again on the next lifeline.
    /// </summary>
    internal void ForgetLifeline()
    {
        _lifeline = IntPtr.Zero;
        _byPointer.Clear();
        _foreign.Clear();
        _markedTaken.Clear();
        Rebuild(_remote);
        Rebuild(_own);
    }

    internal void CopyLivePointers(List<IntPtr> into)
    {
        into.Clear();
        foreach (var pointer in _byPointer.Keys) into.Add(pointer);
    }

    /// <summary>The host says this piton is on the remote climber's rope.</summary>
    internal void Know(ServerPitonPlaced placed)
    {
        if (placed.PitonId == 0 || placed.SourcePitonId == 0 || placed.FromPlayerId < 0) return;
        if (_remote.TryGetValue(placed.PitonId, out var known))
        {
            if (known.Placed.FromPlayerId == placed.FromPlayerId && known.Placed.SourcePitonId == placed.SourcePitonId)
                known.Placed = placed;
            return;
        }

        if (Count >= PitonSync.MaxRemotePitons) return;
        _remote[placed.PitonId] = new Entry { Placed = placed, State = State.Pending };
    }

    /// <summary>The host says this piton is gone.</summary>
    internal void Forget(uint pitonId)
    {
        _markedTaken.Remove(pitonId);
        Withdraw(_remote, pitonId);
    }

    /// <summary>Another climber took up one of ours: the host has already withdrawn it.</summary>
    internal void TakenByOther(uint localId) => Withdraw(_own, localId);

    private static void Withdraw(Dictionary<uint, Entry> entries, uint id)
    {
        if (!entries.TryGetValue(id, out var entry)) return;
        if (entry.State is State.Live or State.Spawning) entry.State = State.Withdrawn;
        else if (entry.State != State.Withdrawn) entries.Remove(id);
    }

    /// <summary>
    /// Fills in where one of ours sits once it is announced, so a rebuilt ghost can have it
    /// back. The announce reads it from the piton the frame it appears.
    /// </summary>
    internal void RecordOwn(uint localId, ServerPitonPlaced placed)
    {
        if (_own.TryGetValue(localId, out var entry)) entry.Placed = placed;
    }

    /// <summary>This climber just took the piton off the wall.</summary>
    internal void MarkTaken(IntPtr pointer)
    {
        if (_byPointer.TryGetValue(pointer, out var key) && !key.Own) _markedTaken.Add(key.Id);
    }

    /// <param name="acceptOwn">The local climber is tied behind this ghost: a piton that
    /// appears on its lifeline and is not the host's is one they just placed.</param>
    internal GhostPitonActions Reconcile(IReadOnlyList<PlacedPiton> placed, Vector3? localPosition, bool acceptOwn, double now)
    {
        _actions.Clear();
        _current.Clear();
        foreach (var piton in placed)
            if (piton.Pointer != IntPtr.Zero) _current.Add(piton.Pointer);

        var attributable = now - _lastReconcileAt <= PitonSync.AttributableGapSeconds;
        _lastReconcileAt = now;

        NoticeDisappearances(localPosition, attributable);
        RecogniseNewcomers(placed, acceptOwn);
        QueueSpawns(now);
        QueueStrips();
        return _actions;
    }

    private void NoticeDisappearances(Vector3? localPosition, bool attributable)
    {
        _gone.Clear();
        foreach (var pointer in _byPointer.Keys)
            if (!_current.Contains(pointer)) _gone.Add(pointer);

        foreach (var pointer in _gone)
        {
            var key = _byPointer[pointer];
            _byPointer.Remove(pointer);
            if (key.Own)
            {
                if (!_own.TryGetValue(key.Id, out var own)) continue;
                _own.Remove(key.Id);
                if (own.State != State.Withdrawn) _actions.Removed.Add(key.Id);
                continue;
            }

            if (!_remote.TryGetValue(key.Id, out var remote)) continue;
            if (remote.State == State.Withdrawn)
            {
                _markedTaken.Remove(key.Id);
                _remote.Remove(key.Id);
            }
            else if (_markedTaken.Remove(key.Id)
                     || (attributable && localPosition.HasValue
                         && Vector3.DistanceSquared(localPosition.Value, remote.Position)
                            <= PitonSync.RecoverReachMeters * PitonSync.RecoverReachMeters))
            {
                _actions.Recovered.Add(key.Id);
                _remote.Remove(key.Id);
            }
            else
            {
                remote.State = State.Abandoned;
                remote.Pointer = IntPtr.Zero;
            }
        }

        _foreign.RemoveWhere(pointer => !_current.Contains(pointer));
    }

    private void RecogniseNewcomers(IReadOnlyList<PlacedPiton> placed, bool acceptOwn)
    {
        foreach (var piton in placed)
        {
            var pointer = piton.Pointer;
            if (pointer == IntPtr.Zero || _byPointer.ContainsKey(pointer) || _foreign.Contains(pointer)) continue;
            if (TryClaim(_remote, false, piton) || TryClaim(_own, true, piton)) continue;
            if (!acceptOwn)
            {
                _foreign.Add(pointer);
                continue;
            }

            var id = _ids.Allocate();
            _own[id] = new Entry
            {
                State = State.Live,
                Pointer = pointer,
                Placed = new ServerPitonPlaced
                {
                    SourcePitonId = id,
                    PosX = piton.Position.X,
                    PosY = piton.Position.Y,
                    PosZ = piton.Position.Z,
                    RopeOwnerId = RopeOwnerId,
                },
            };
            _byPointer[pointer] = (true, id);
            _actions.Announce.Add((id, pointer));
        }
    }

    /// <summary>A piton created for an entry whose pointer the spawn could not tell apart.</summary>
    private bool TryClaim(Dictionary<uint, Entry> entries, bool own, PlacedPiton piton)
    {
        foreach (var pair in entries)
        {
            var entry = pair.Value;
            if (entry.Pointer != IntPtr.Zero || entry.State != State.Spawning) continue;
            if (Vector3.DistanceSquared(entry.Position, piton.Position) > PitonSync.SamePlaceMeters * PitonSync.SamePlaceMeters)
                continue;
            entry.Pointer = piton.Pointer;
            entry.State = State.Live;
            _byPointer[piton.Pointer] = (own, pair.Key);
            return true;
        }

        return false;
    }

    private void QueueSpawns(double now)
    {
        if (!SpawnReplicas) return;
        QueueSpawns(_own, true, now);
        QueueSpawns(_remote, false, now);
    }

    private void QueueSpawns(Dictionary<uint, Entry> entries, bool own, double now)
    {
        foreach (var pair in entries)
        {
            if (_actions.Spawn.Count >= PitonSync.MaxSpawnsPerReconcile) return;
            var entry = pair.Value;
            if (entry.State != State.Pending || now < entry.RetryAt) continue;
            entry.State = State.Spawning;
            _actions.Spawn.Add((own, pair.Key, entry.Placed));
        }
    }

    private void QueueStrips()
    {
        foreach (var entry in _remote.Values)
            if (entry.State == State.Withdrawn && _current.Contains(entry.Pointer)) _actions.Strip.Add(entry.Pointer);
        foreach (var entry in _own.Values)
            if (entry.State == State.Withdrawn && _current.Contains(entry.Pointer)) _actions.Strip.Add(entry.Pointer);
    }

    /// <summary>The piton the native side just created for this entry, if it could tell which one it was.</summary>
    internal void Spawned(bool own, uint id, IntPtr pointer)
    {
        var entries = own ? _own : _remote;
        if (pointer == IntPtr.Zero || !entries.TryGetValue(id, out var entry)) return;
        entry.Pointer = pointer;
        if (entry.State == State.Spawning) entry.State = State.Live;
        _byPointer[pointer] = (own, id);
    }

    internal void SpawnFailed(bool own, uint id, double now)
    {
        var entries = own ? _own : _remote;
        if (!entries.TryGetValue(id, out var entry) || entry.Pointer != IntPtr.Zero) return;
        if (entry.State == State.Withdrawn)
        {
            entries.Remove(id);
            return;
        }

        if (entry.State != State.Spawning) return;
        entry.State = State.Pending;
        entry.RetryAt = now + PitonSync.SpawnRetrySeconds;
    }

    /// <summary>The native side made the piton but also something else it cannot place.</summary>
    internal void Ignore(IntPtr pointer)
    {
        if (pointer != IntPtr.Zero) _foreign.Add(pointer);
    }

    internal bool Tracks(IntPtr pointer) => _byPointer.ContainsKey(pointer) || _foreign.Contains(pointer);
}
