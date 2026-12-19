using System;
using CairnMultiplayerMod.Internal.Extensions;
using CairnMultiplayerMod.Internal.Game.Players;
using Vector3 = System.Numerics.Vector3;

namespace CairnMultiplayerMod.Internal.Game;

/// <summary>The game side of the public mod API, read on the game thread.</summary>
internal sealed class ExtensionGameBridge : IExtensionGameBridge
{
    private readonly Func<bool> _isLobbyPanelOpen;
    private readonly Func<bool> _tryOpenLobbyPanel;

    internal ExtensionGameBridge(Func<bool> isLobbyPanelOpen, Func<bool> tryOpenLobbyPanel)
    {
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
}
