using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal;
using CairnMultiplayerMod.Internal.Game;
using CairnMultiplayerMod.Internal.Game.MainMenu;
using CairnMultiplayerMod.Internal.Game.Players;
using CairnMultiplayerMod.Internal.Game.World;
using CairnMultiplayerMod.Internal.Networking;
using MelonLoader;

namespace CairnMultiplayerMod.Bootstrap;

public partial class Mod
{
    private void OnStartRequested()
    {
        if (StartGame.HasPending)
        {
            _panel.SetStatus("Launch already in progress.", true);
            return;
        }
        if (!Lobby.IsInLobby)
        {
            _panel.SetStatus("Not connected to a lobby.", false);
            return;
        }
        if (!Lobby.IsHost)
        {
            _panel.SetStatus("Only the host can start.", true);
            return;
        }

        var rules = Lobby.CurrentModeRules;
        var world = Lobby.CurrentWorld;
        // The host's own launch would fail after everyone else's had begun.
        var blocked = SummitWorldInterop.WhyUnavailable(world);
        if (blocked != null)
        {
            _panel.SetStatus(blocked, true);
            return;
        }

        _panel.SetStatus($"Starting {rules.Name} on {ClimbWorlds.Name(world)}...", true);
        Lobby.BroadcastStart(BuildStartGame(rules, world));
    }

    /// <summary>The mode decides the difficulty and the lobby the destination; the rest are
    /// launch conveniences that have always been the same for every lobby.</summary>
    private static ServerStartGame BuildStartGame(MultiplayerModeRules rules, ClimbWorld world) => new()
    {
        Difficulty = (int)rules.Difficulty,
        SkipTutorials = true,
        SkipPractice = true,
        AssistEnabled = false,
        Mode = (byte)rules.Mode,
        ExtraConstraints = (int)rules.ExtraConstraints,
        World = (int)world,
    };

    private void OnHostRequested(HostConfig config)
    {
        config = WithLocalSteamIdentity(config);
        LoggerInstance.Msg($"Creating Steam lobby '{config.LobbyName}' as '{config.PlayerName}' " +
                           $"(max {config.MaxPlayers}, {config.Visibility}, {config.Mode}, {config.World})...");
        ModConfig.PlayerName.Value = config.PlayerName;
        // A size the mode imposed is not the host's choice: keep the one they last picked.
        if (!MultiplayerModes.FixesLobbySize(config.Mode)) ModConfig.MaxPlayers.Value = config.MaxPlayers;
        MelonPreferences.Save();

        _panel.SetCurrentLobbyName(config.LobbyName);
        BeginConnecting("Creating lobby");

        try
        {
            TrackConnectionRequest(Lobby.CreateLobby(config), "CreateLobby", "Failed to create lobby.");
        }
        catch (Exception exception)
        {
            ReportLobbyException("CreateLobby", exception);
        }
    }

    private Task<bool> _connectionRequest;
    private string _connectionOperation;
    private string _connectionFailureMessage;

    /// <summary>
    /// Watched from OnUpdate instead of awaited, for the same reason as the lobby browser:
    /// with no Unity SynchronizationContext an await continuation runs on a worker, and the
    /// failure path drives the panel's Unity objects.
    /// </summary>
    private void TrackConnectionRequest(Task<bool> request, string operation, string failureMessage)
    {
        _connectionRequest = request;
        _connectionOperation = operation;
        _connectionFailureMessage = failureMessage;
        // A request refused on the spot (Steam unavailable, busy) is answered right away,
        // still on the Unity thread.
        CompleteConnectionRequest();
    }

    private void CompleteConnectionRequest()
    {
        if (_connectionRequest?.IsCompleted != true) return;
        var request = _connectionRequest;
        _connectionRequest = null;
        try
        {
            if (!request.GetAwaiter().GetResult())
                FinishFailedConnection(_connectionFailureMessage);
        }
        catch (Exception exception)
        {
            ReportLobbyException(_connectionOperation, exception);
        }
    }

    private HostConfig WithLocalSteamIdentity(HostConfig config) => new()
    {
        PlayerName = GetSteamPlayerName(),
        LobbyName = config.LobbyName,
        MaxPlayers = MultiplayerModes.ClampLobbySize(config.Mode, config.MaxPlayers),
        Visibility = config.Visibility,
        Mode = config.Mode,
        World = config.World,
    };

    private Task<List<LobbyEntry>> _browserRequest;

    private void OnBrowseRequested()
    {
        if (_browserRequest != null) return;
        LoggerInstance.Msg("[Browse] Requesting Steam lobby list...");
        try
        {
            _browserRequest = Lobby.RequestLobbyList();
        }
        catch (Exception exception)
        {
            LoggerInstance.Error($"[Browse] Failed: {exception}");
            _panel.SetBrowserLobbies(Array.Empty<LobbyEntry>());
        }
    }

    private void CompleteBrowserRequest()
    {
        if (_browserRequest?.IsCompleted != true) return;
        var request = _browserRequest;
        _browserRequest = null;
        // MelonLoader need not provide a Unity SynchronizationContext. An await
        // continuation can run on a worker and crash native UI creation/destruction.
        // Consume the result from OnUpdate, which always owns the Unity thread.
        try { _panel.SetBrowserLobbies(request.GetAwaiter().GetResult()); }
        catch (Exception exception)
        {
            LoggerInstance.Error($"[Browse] Failed: {exception}");
            _panel.SetBrowserLobbies(Array.Empty<LobbyEntry>());
        }
    }

    private void OnJoinByLobbyIdRequested(ulong lobbyId)
    {
        LoggerInstance.Msg($"[Browse] Joining lobby {lobbyId}...");
        BeginConnecting("Joining lobby");
        try
        {
            TrackConnectionRequest(Lobby.JoinById(lobbyId), "JoinById", "Failed to join lobby.");
        }
        catch (Exception exception)
        {
            ReportLobbyException("JoinById", exception);
        }
    }

    private void OnJoinByCodeRequested(string roomCode)
    {
        string playerName = GetSteamPlayerName();
        LoggerInstance.Msg($"Joining lobby '{roomCode}' as '{playerName}'...");
        ModConfig.PlayerName.Value = playerName;
        BeginConnecting($"Joining {roomCode}");

        try
        {
            TrackConnectionRequest(Lobby.JoinByCode(roomCode), "JoinByCode", $"Lobby {roomCode} not found.");
        }
        catch (Exception exception)
        {
            ReportLobbyException("JoinByCode", exception);
        }
    }

    private void FinishFailedConnection(string fallbackMessage)
    {
        _connectingStart = null;
        if (string.IsNullOrEmpty(_lastLobbyError))
            _panel.SetStatus(fallbackMessage, false);
    }

    private void ReportLobbyException(string operation, Exception exception)
    {
        LoggerInstance.Error($"[CairnMP] {operation} failed: {exception}");
        _connectingStart = null;
        _panel.SetStatus($"Failed: {exception.Message}", false);
    }

    private void BeginConnecting(string verb)
    {
        _connectingVerb = verb;
        _connectingStart = DateTime.UtcNow;
        _lastLobbyError = null;
        _panel.SetConnecting($"{verb}...");
    }

    private void OnDisconnectRequested()
    {
        SetMultiplayerModeActive(false);
        StartGame.Cancel();
        _runtimeState.ModeRules = MultiplayerModes.RopeTeam;
        Lobby.Leave();
        Network.Disconnect();
        WeatherInterop.ResetRemoteState();
        // Leave() already untied when a lobby was up. With no lobby, the tie and
        // the partner's body are still here, so untie before the body is removed.
        Rope.ClearLinks();
        RemotePlayerManager.ClearAll();
        PingMarkerManager.ClearAll();
        Bivouac.ForceResume();
        _panel.SetStatus("Disconnected", false);
        LoggerInstance.Msg("Left lobby.");
    }

    /// <summary>The native Story choice is an explicit opt-out from CairnMP gameplay.
    /// Leave any lobby before Cairn opens the solo save flow, and keep every feature
    /// dormant until a new multiplayer handshake succeeds.</summary>
    private void OnSoloModeSelected()
    {
        var wasInMultiplayer = _multiplayerModeActive || Lobby.IsInLobby || Network.IsConnected;
        OnDisconnectRequested();
        _panel.Hide();
        _mainMenu.RestoreNativeMenu();
        if (wasInMultiplayer)
            LoggerInstance.Msg("[CairnMP] Solo mode selected — multiplayer features disabled for vanilla play.");
    }

    private void SetMultiplayerModeActive(bool active)
    {
        if (_multiplayerModeActive == active) return;

        _multiplayerModeActive = active;
        if (active)
        {
            Features?.NotifySessionStarted();
            return;
        }

        Features?.NotifySessionEnded();
        _hud?.Clear();
        PingMarkerManager.ClearAll();
    }

    private string GetSteamPlayerName()
    {
        var name = Lobby.LocalPersonaName;
        if (!string.IsNullOrWhiteSpace(name))
            return name.Trim();

        return string.IsNullOrWhiteSpace(ModConfig.PlayerName?.Value)
            ? "Player"
            : ModConfig.PlayerName.Value.Trim();
    }

}
