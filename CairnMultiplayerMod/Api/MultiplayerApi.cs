using System;
using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Extensions;

namespace CairnMultiplayer.Api;

/// <summary>Managed, host-authoritative integration surface exposed by CairnMP.</summary>
public static class MultiplayerApi
{
    /// <summary>Version of this public C# contract, independent from the network protocol.</summary>
    public const int Version = 2;

    /// <summary>
    /// The <see cref="Version"/> of the CairnMP installed with the game. <c>Version</c> is a
    /// constant, so a mod sees the value it was compiled against: read this one at run time.
    /// </summary>
    public static int InstalledVersion => Version;

    internal static ExtensionRuntime Runtime { get; } = new();

    public static bool IsConnected => Runtime.IsConnected;

    /// <summary>
    /// The host has admitted the local player: commands now reach it. Becomes true just before
    /// <see cref="SessionReady"/> and false when the session ends.
    /// </summary>
    public static bool IsSessionReady => Runtime.IsSessionReady;

    public static bool IsHost => Runtime.IsHost;
    public static MultiplayerPlayer LocalPlayer => Runtime.LocalPlayer;
    public static IReadOnlyList<MultiplayerPlayer> Players => Runtime.Players;

    /// <summary>Finds a player of the current session by CairnMP player id.</summary>
    public static bool TryGetPlayer(int playerId, out MultiplayerPlayer player)
        => Runtime.TryGetPlayer(playerId, out player);

    /// <summary>Reads where a player of the current session is and what they are doing.</summary>
    public static bool TryGetPresence(int playerId, out PlayerPresence presence)
        => Runtime.TryGetPresence(playerId, out presence);

    /// <summary>
    /// Reads where a player of the session is, with the way they face. A player has a pose
    /// while they are in game. Call it on the game thread: elsewhere it returns false.
    /// </summary>
    public static bool TryGetPlayerPose(int playerId, out PlayerPose pose)
        => Runtime.TryGetPlayerPose(playerId, out pose);

    /// <summary>Reads the CairnMP lobby the local player is in, while connected.</summary>
    public static bool TryGetLobby(out LobbyInfo lobby) => Runtime.TryGetLobby(out lobby);

    /// <summary>CairnMP's lobby panel is on screen. While it is, leave input to it.</summary>
    public static bool IsLobbyPanelOpen => Runtime.IsLobbyPanelOpen;

    /// <summary>
    /// Opens CairnMP's lobby panel, where players host, join and browse lobbies. It opens from
    /// the main menu only, as with CairnMP's own shortcut: elsewhere this returns false.
    /// </summary>
    public static bool TryOpenLobbyPanel() => Runtime.TryOpenLobbyPanel();

    public static event Action SessionReady
    {
        add => Runtime.SessionReady += value;
        remove => Runtime.SessionReady -= value;
    }

    public static event Action SessionEnded
    {
        add => Runtime.SessionEnded += value;
        remove => Runtime.SessionEnded -= value;
    }

    public static event Action<MultiplayerPlayer> PlayerJoined
    {
        add => Runtime.PlayerJoined += value;
        remove => Runtime.PlayerJoined -= value;
    }

    public static event Action<MultiplayerPlayer> PlayerLeft
    {
        add => Runtime.PlayerLeft += value;
        remove => Runtime.PlayerLeft -= value;
    }

    /// <summary>A player's activity or scene changed, the local player's included.</summary>
    public static event Action<PlayerPresence> PlayerPresenceChanged
    {
        add => Runtime.PlayerPresenceChanged += value;
        remove => Runtime.PlayerPresenceChanged -= value;
    }

    /// <summary>Raised when the host isolates a repeatedly failing extension for this session.</summary>
    public static event Action<string, string> ExtensionDisabled
    {
        add => Runtime.ExtensionDisabled += value;
        remove => Runtime.ExtensionDisabled -= value;
    }

    /// <summary>Registers one integration. Registration ids are lowercase and globally unique.</summary>
    public static MultiplayerExtension RegisterExtension(ExtensionRegistration registration)
        => Runtime.Register(registration);
}
