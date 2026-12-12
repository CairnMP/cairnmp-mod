using System;
using System.Collections.Generic;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game.Bivouac;
using HarmonyLib;
using Il2Cpp;
using Il2CppTheGameBakers.Cairn;
using Il2CppTheGameBakers.Cairn.Netplay;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// A tied climber's Climbot is parked on their own machine while the tie lasts, so the rope
/// their ghost Climbot would draw is hidden here until they untie. The rope object is left in
/// place. Do not force <see cref="RobotPawnController.ShouldDisplayRope"/> off, and do not patch
/// the remote climbot's own update. Either one calls into il2cpp while that climbot has no
/// frame and kills the runtime. The practice climber's climbot stays inactive.
/// </summary>
internal static class ClimbotRopePatch
{
    private static readonly HarmonyLib.Harmony Harmony = new("CairnMultiplayerMod.ClimbotRope");
    private static readonly HashSet<IntPtr> RendererPointers = new();
    private static bool _installed;
    private static bool _logged;

    public static void Install()
    {
        if (_installed) return;
        try
        {
            var line = AccessTools.Method(typeof(LogicalRopeRenderer), nameof(LogicalRopeRenderer.LateUpdate))
                       ?? throw new MissingMethodException(nameof(LogicalRopeRenderer), nameof(LogicalRopeRenderer.LateUpdate));
            Harmony.Patch(line, postfix: new HarmonyMethod(typeof(ClimbotRopePatch), nameof(AfterRopeLine)));
            _installed = true;
        }
        catch (Exception ex)
        {
            Harmony.UnpatchSelf();
            ModLog.Warning("[Rope] Climbot rope hook unavailable: " + ex.Message);
        }
    }

    public static void Uninstall()
    {
        Harmony.UnpatchSelf();
        RendererPointers.Clear();
        _installed = false;
        _logged = false;
    }

    private static bool SaveStillLoading()
    {
        try
        {
            var manager = GlobalGameManager.Instance;
            if (manager == null) return false;
            var loading = manager.loadingState;
            return loading == GlobalGameManager.LoadingState.Loading
                || loading == GlobalGameManager.LoadingState.PreLoaded
                || loading == GlobalGameManager.LoadingState.Loaded
                || loading == GlobalGameManager.LoadingState.GearingUp
                || loading == GlobalGameManager.LoadingState.Initialized
                || loading == GlobalGameManager.LoadingState.LoadingSave;
        }
        catch (Exception ex)
        {
            ModLog.SuppressedException("rope.climbot-save-load", ex);
            return false;
        }
    }

    /// <summary>
    /// Hides a tied climber's climbot rope. Caller must already know this climbot has a frame.
    /// </summary>
    internal static void HideRemote(NetplayRemoteClimbot climbot)
    {
        if (climbot == null || climbot.Pointer == IntPtr.Zero || SaveStillLoading()) return;
        try
        {
            var rope = climbot.Rope;
            if (rope == null || rope.Pointer == IntPtr.Zero || !rope.IsInitialized) return;
            Suppress(rope);
        }
        catch (Exception ex) { ModLog.SuppressedException("rope.remote-climbot-hide", ex); }
    }

    /// <summary>Puts a climbot rope back once its climber is untied. Does not destroy it.</summary>
    internal static void ShowRemote(NetplayRemoteClimbot climbot)
    {
        if (climbot == null || climbot.Pointer == IntPtr.Zero || SaveStillLoading()) return;
        try
        {
            var rope = climbot.Rope;
            if (rope == null || rope.Pointer == IntPtr.Zero || !rope.IsInitialized) return;
            Reveal(rope);
        }
        catch (Exception ex) { ModLog.SuppressedException("rope.remote-climbot-show", ex); }
    }

    private static void AfterRopeLine(LogicalRopeRenderer __instance)
    {
        if (__instance == null || !RendererPointers.Contains(__instance.Pointer)) return;
        if (SaveStillLoading() || BivouacSyncGate.AtCamp) return;
        try { HideLine(__instance); }
        catch (Exception ex) { ModLog.SuppressedException("rope.climbot-line", ex); }
    }

    private static void Reveal(LogicalRope rope)
    {
        if (rope == null || rope.Pointer == IntPtr.Zero || !rope.IsInitialized) return;
        rope.SetVisible(true, false);
        rope.shouldUseRopeLineRendererLateUpdate = true;
        var renderer = rope.logicalRopeRenderer;
        if (renderer != null)
        {
            RendererPointers.Remove(renderer.Pointer);
            renderer.shouldUseRopeLineRendererLateUpdate = true;
            var line = renderer.lineRenderer;
            if (line != null) line.enabled = true;
        }

        var parts = rope.ropeParts;
        if (parts == null) return;
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part == null) continue;
            part.Visible = true;
            var meshes = part.GetComponentsInChildren<Renderer>(true);
            if (meshes == null) continue;
            for (var mesh = 0; mesh < meshes.Length; mesh++)
                if (meshes[mesh] != null) meshes[mesh].enabled = true;
        }
    }

    private static void Suppress(LogicalRope rope)
    {
        if (rope == null || rope.Pointer == IntPtr.Zero || !rope.IsInitialized) return;
        // deactivateRopeOnHide stays false: the climbot's own update still reads this rope.
        if (rope.Visible)
            rope.SetVisible(false, false);
        rope.shouldUseRopeLineRendererLateUpdate = false;
        var renderer = rope.logicalRopeRenderer;
        if (renderer != null)
        {
            RendererPointers.Add(renderer.Pointer);
            HideLine(renderer);
        }

        var parts = rope.ropeParts;
        if (parts != null)
        {
            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part == null) continue;
                part.Visible = false;
                var meshes = part.GetComponentsInChildren<Renderer>(true);
                if (meshes == null) continue;
                for (var mesh = 0; mesh < meshes.Length; mesh++)
                    if (meshes[mesh] != null) meshes[mesh].enabled = false;
            }
        }

        if (_logged) return;
        _logged = true;
        ModLog.Info("[Rope] A tied climber's Climbot rope stays off.");
    }

    private static void HideLine(LogicalRopeRenderer renderer)
    {
        renderer.shouldUseRopeLineRendererLateUpdate = false;
        var line = renderer.lineRenderer;
        if (line != null) line.enabled = false;
    }
}
