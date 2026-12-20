using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using Il2Cpp;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.World;

/// <summary>
/// Hides a teleport behind Cairn's own black screen, the one its falls fade through: the
/// screen goes dark, the climber moves, the camera catches up out of sight, and the screen
/// comes back. When that screen is missing or busy, the climber moves at once instead.
/// </summary>
internal static class TeleportFade
{
    private const string CallerName = "CairnMP";

    private enum Phase { Idle, Darkening, Holding, Uncovering }

    private static Phase _phase;
    private static float _phaseStartedAt;
    private static Vector3 _target;
    private static float _yaw;
    private static Action<string> _onCancelled;
    private static Vector3 _lastCameraPosition;
    private static int _stillCameraFrames;

    internal static bool IsActive => _phase != Phase.Idle;

    /// <summary>
    /// Starts darkening the screen; the climber moves once it is dark. False when Cairn's
    /// screen cannot be used. <paramref name="onCancelled"/> hears why when the climber can
    /// no longer move by then.
    /// </summary>
    internal static bool TryStart(Vector3 target, float yawDeg, Action<string> onCancelled)
    {
        var screen = TryGetScreen();
        try
        {
            if (screen == null || !screen.IsClosed || screen.IsInProgress()) return false;
            screen.Show(BlackScreen.FadeType.Simple, TeleportPolicy.FadeOutSeconds, CallerName, false);
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.fade-out", exception);
            return false;
        }

        _target = target;
        _yaw = yawDeg;
        _onCancelled = onCancelled;
        Enter(Phase.Darkening);
        return true;
    }

    internal static void Tick()
    {
        if (_phase == Phase.Idle) return;
        try
        {
            var seconds = Time.unscaledTime - _phaseStartedAt;
            if (_phase == Phase.Darkening)
            {
                if (TeleportPolicy.ShouldMoveNow(seconds, ScreenAlpha())) Move();
                return;
            }

            if (_phase == Phase.Uncovering)
            {
                if (TeleportPolicy.CanUncover(seconds, ScreenBusy())) Uncover();
                return;
            }

            var camera = CameraPosition();
            _stillCameraFrames = (camera - _lastCameraPosition).magnitude < TeleportPolicy.StillCameraMeters
                ? _stillCameraFrames + 1
                : 0;
            _lastCameraPosition = camera;
            if (TeleportPolicy.ShouldReveal(seconds, _stillCameraFrames)) Reveal();
        }
        catch (Exception exception)
        {
            ModLog.Warning($"[Teleport] fade tick failed: {exception.Message}");
            Reveal();
        }
    }

    private static void Move()
    {
        if (!TeleportInterop.MoveAfterFade(_target, _yaw, out var refused))
        {
            _onCancelled?.Invoke(refused);
            Reveal();
            return;
        }

        _lastCameraPosition = CameraPosition();
        _stillCameraFrames = 0;
        Enter(Phase.Holding);
    }

    /// <summary>
    /// Cairn drops a hide that arrives while its fade to black still runs, and the screen then
    /// stays black: a climber who grabbed the wall in the frame the screen went dark was left
    /// blind. The screen comes back once that fade has ended.
    /// </summary>
    private static void Reveal()
    {
        _onCancelled = null;
        Enter(Phase.Uncovering);
    }

    private static void Uncover()
    {
        _phase = Phase.Idle;
        try { TryGetScreen()?.Hide(BlackScreen.FadeType.Simple, TeleportPolicy.FadeInSeconds, CallerName, false); }
        catch (Exception exception) { ModLog.SuppressedException("teleport.fade-in", exception); }
    }

    private static void Enter(Phase phase)
    {
        _phase = phase;
        _phaseStartedAt = Time.unscaledTime;
    }

    /// <summary>An unreadable screen counts as dark, so the move does not wait for nothing.</summary>
    private static float ScreenAlpha()
    {
        try { return TryGetScreen()?.GetCurrAlpha() ?? 1f; }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.fade-alpha", exception);
            return 1f;
        }
    }

    /// <summary>An unreadable screen counts as idle, so it is told to come back rather than left black.</summary>
    private static bool ScreenBusy()
    {
        try { return TryGetScreen()?.IsInProgress() ?? false; }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.fade-busy", exception);
            return false;
        }
    }

    private static Vector3 CameraPosition()
    {
        var camera = Camera.main;
        return camera != null ? camera.transform.position : Vector3.zero;
    }

    private static BlackScreen TryGetScreen()
    {
        try { return MoSingleton<GlobalUIs>.Instance?.blackScreen; }
        catch (Exception exception)
        {
            ModLog.SuppressedException("teleport.resolve-black-screen", exception);
            return null;
        }
    }
}
