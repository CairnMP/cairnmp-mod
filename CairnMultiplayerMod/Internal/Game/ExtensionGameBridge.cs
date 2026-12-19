using System;
using CairnMultiplayerMod.GameApi;
using CairnMultiplayerMod.Internal.Extensions;
using CairnMultiplayerMod.Internal.Game.Players;
using CairnMultiplayerMod.Internal.Game.World;
using Vector3 = System.Numerics.Vector3;

namespace CairnMultiplayerMod.Internal.Game;

/// <summary>The game side of the public mod API, read on the game thread.</summary>
internal sealed class ExtensionGameBridge : IExtensionGameBridge
{
    private readonly IChatApi _chat;
    private readonly IGameHudApi _hud;
    private readonly Func<bool> _isLobbyPanelOpen;
    private readonly Func<bool> _tryOpenLobbyPanel;

    internal ExtensionGameBridge(IChatApi chat, IGameHudApi hud, Func<bool> isLobbyPanelOpen,
        Func<bool> tryOpenLobbyPanel)
    {
        _chat = chat;
        _hud = hud;
        _isLobbyPanelOpen = isLobbyPanelOpen;
        _tryOpenLobbyPanel = tryOpenLobbyPanel;
    }

    public bool IsLobbyPanelOpen => _isLobbyPanelOpen();

    public bool TryOpenLobbyPanel() => _tryOpenLobbyPanel();

    public bool TryGetLocalPose(out Vector3 position, out float yawDegrees)
    {
        position = default;
        yawDegrees = 0f;
        if (!PawnCaptureInterop.TryGetLocalBodyRoot(out var bodyRoot) ||
            !LocalPlayerInterop.TryGetPose(out _, out yawDegrees))
            return false;
        position = new Vector3(bodyRoot.x, bodyRoot.y, bodyRoot.z);
        return true;
    }

    public bool TryGetRemoteBodyPosition(int playerId, out Vector3 position)
    {
        position = default;
        if (!RemotePlayerManager.TryGetGhostTransform(playerId, out var body)) return false;
        var point = body.position;
        position = new Vector3(point.x, point.y, point.z);
        return true;
    }

    public void AddChatLine(string text) => _chat.AddSystemLine(text);

    public IDisposable AddChatCommand(string name, string usage, string description, Action<string> run)
        => _chat.AddCommand(name, usage, description, run);

    public void ShowHudMessage(string id, string text, float seconds) => _hud.ShowMessage(id, text, seconds);

    public void HideHudMessage(string id) => _hud.HideMessage(id);

    // The host's own climber gets the checks a ServerTeleport gets on a client.
    public bool TryTeleportLocalPlayer(Vector3 position, float yawDegrees)
        => !GameLifecycleService.IsLocalInBivouac() &&
           TeleportInterop.TeleportLocalPlayer(new UnityEngine.Vector3(position.X, position.Y, position.Z),
               yawDegrees);
}
