using System;
using System.Collections.Generic;
using System.Numerics;

namespace CairnMultiplayer.Api;

/// <summary>Whether peers may join a lobby without this extension.</summary>
public enum ExtensionRequirement
{
    Optional = 0,
    Required = 1,
}

/// <summary>Public outcome of an authoritative command.</summary>
public enum CommandStatus
{
    Committed = 0,
    Rejected = 1,
    Failed = 2,
    TimedOut = 3,
    Unavailable = 4,
}

/// <summary>Stable identity and compatibility policy of a third-party integration.</summary>
public sealed class ExtensionRegistration
{
    public ExtensionRegistration(string id, Version version)
    {
        Id = id;
        Version = version;
    }

    public string Id { get; }
    public Version Version { get; }
    public Version MinimumPeerVersion { get; init; }
    public Version MaximumPeerVersion { get; init; }
    public ExtensionRequirement Requirement { get; init; } = ExtensionRequirement.Optional;

    /// <summary>
    /// The name players read when the mod is missing or does not match, such as "Custom Gym".
    /// At most 64 characters. Without one, players read the id.
    /// </summary>
    public string DisplayName { get; init; }
}

/// <summary>Transport-independent player identity exposed to integrations.</summary>
public readonly struct MultiplayerPlayer
{
    public MultiplayerPlayer(int id, string name, bool isLocal, bool isHost)
    {
        Id = id;
        Name = name ?? "";
        IsLocal = isLocal;
        IsHost = isHost;
    }

    public int Id { get; }
    public string Name { get; }
    public bool IsLocal { get; }
    public bool IsHost { get; }
}

/// <summary>What a player is doing, as CairnMP last heard it. Values are stable.</summary>
public enum PlayerActivity
{
    Unknown = 0,
    InMenu = 1,
    Loading = 2,
    InGame = 3,
    Bivouac = 4,
}

/// <summary>Where a player is and what they are doing, as CairnMP last heard it.</summary>
public readonly struct PlayerPresence
{
    public PlayerPresence(int playerId, PlayerActivity activity, string sceneName)
    {
        PlayerId = playerId;
        Activity = activity;
        SceneName = sceneName ?? "";
    }

    public int PlayerId { get; }
    public PlayerActivity Activity { get; }

    /// <summary>
    /// The gameplay scene CairnMP reports for this player, such as "2_Kami": the last zone
    /// their game loaded, which is not always where they stand. Read their pose for that.
    /// </summary>
    public string SceneName { get; }
}

/// <summary>Where a player of the session is, on this player's screen.</summary>
public readonly struct PlayerPose
{
    public PlayerPose(int playerId, Vector3 position, float yawDegrees, bool fromBody)
    {
        PlayerId = playerId;
        Position = position;
        YawDegrees = yawDegrees;
        FromBody = fromBody;
    }

    public int PlayerId { get; }

    /// <summary>
    /// The climber's body root, about hip height, in Cairn's world coordinates: the point
    /// CairnMP builds each climber's animation from, the same for every player.
    /// </summary>
    public Vector3 Position { get; }

    /// <summary>The way the climber faces, around the vertical axis.</summary>
    public float YawDegrees { get; }

    /// <summary>
    /// True when <see cref="Position"/> follows the climber's body as this game draws it. False
    /// when this game does not show their body, during a load for instance: it is then where
    /// their last animation frame put it.
    /// </summary>
    public bool FromBody { get; }
}

/// <summary>The rules a lobby plays under. <see cref="Other"/> is a mode this API does not name.</summary>
public enum LobbyMode
{
    Other = 0,
    RopeTeam = 1,
    FreeSolo = 2,
    Race = 3,
}

/// <summary>Where a lobby climbs. <see cref="Other"/> is a destination this API does not name.</summary>
public enum LobbyWorld
{
    Other = 0,
    Kami = 1,
    Lamu = 2,
    Haken = 3,
    Ruka = 4,
}

/// <summary>The CairnMP lobby the local player is in.</summary>
public readonly struct LobbyInfo
{
    public LobbyInfo(string roomCode, LobbyMode mode, string modeName, LobbyWorld world, int maxPlayers,
        bool isPublic)
    {
        RoomCode = roomCode ?? "";
        Mode = mode;
        ModeName = modeName ?? "";
        World = world;
        MaxPlayers = maxPlayers;
        IsPublic = isPublic;
    }

    /// <summary>
    /// The code friends type to join. Show it to the local player, and never send it anywhere:
    /// anyone holding it can join the lobby.
    /// </summary>
    public string RoomCode { get; }

    public LobbyMode Mode { get; }

    /// <summary>The mode's English name, such as "Free solo".</summary>
    public string ModeName { get; }

    public LobbyWorld World { get; }
    public int MaxPlayers { get; }

    /// <summary>The lobby is listed in CairnMP's public browser.</summary>
    public bool IsPublic { get; }
}

/// <summary>
/// CairnMP functions a mod turns off for the local player during an activity of its own,
/// such as a training room. Each one stays on unless a held context turns it off.
/// </summary>
public sealed class SessionContext
{
    /// <summary>
    /// The rope control ties the local climber to a teammate, and its prompt shows. Off, the
    /// control no longer ties them in and the prompt stays hidden. It still unties them, the
    /// cut prompt still shows, and the rope's own safety, which unties a climber who leaves
    /// or dies, stays on. A teammate can still tie in to them.
    /// </summary>
    public bool RopeLinking { get; init; } = true;

    /// <summary>
    /// A death waits on the death screen while a teammate can still help. Off, the local
    /// climber's death plays out at once, as in solo, and the lobby hears they are out.
    /// </summary>
    public bool HeldDeaths { get; init; } = true;

    /// <summary>
    /// The local climber's pitons reach the lobby, and the other climbers' pitons show here.
    /// Off, CairnMP does neither. Pitons still on the wall when it turns back on reach the
    /// lobby then.
    /// </summary>
    public bool PitonSync { get; init; } = true;

    internal static SessionContext Everything { get; } = new();

    /// <summary>A function stays on only while every held context leaves it on.</summary>
    internal static SessionContext Combine(IEnumerable<SessionContext> held)
    {
        bool ropeLinking = true, heldDeaths = true, pitonSync = true;
        foreach (var context in held)
        {
            ropeLinking &= context.RopeLinking;
            heldDeaths &= context.HeldDeaths;
            pitonSync &= context.PitonSync;
        }
        return ropeLinking && heldDeaths && pitonSync
            ? Everything
            : new SessionContext { RopeLinking = ropeLinking, HeldDeaths = heldDeaths, PitonSync = pitonSync };
    }
}

/// <summary>Final authoritative outcome of a command request.</summary>
public readonly struct CommandResult
{
    public CommandResult(uint requestId, CommandStatus status, string reason)
    {
        RequestId = requestId;
        Status = status;
        Reason = reason ?? "";
    }

    public uint RequestId { get; }
    public CommandStatus Status { get; }
    public string Reason { get; }
    public bool Committed => Status == CommandStatus.Committed;
}

/// <summary>One authoritative replicated-state update.</summary>
public readonly struct ReplicatedStateChange<T>
{
    public ReplicatedStateChange(int scopePlayerId, ulong revision, bool removed, T value)
    {
        ScopePlayerId = scopePlayerId;
        Revision = revision;
        Removed = removed;
        Value = value;
    }

    /// <summary>Zero for global state; otherwise the owning CairnMP player id.</summary>
    public int ScopePlayerId { get; }
    public ulong Revision { get; }
    public bool Removed { get; }
    public T Value { get; }
}

/// <summary>One transient event committed and emitted by the host.</summary>
public readonly struct MultiplayerEventMessage<T>
{
    public MultiplayerEventMessage(int sourcePlayerId, T payload)
    {
        SourcePlayerId = sourcePlayerId;
        Payload = payload;
    }

    public int SourcePlayerId { get; }
    public T Payload { get; }
}
