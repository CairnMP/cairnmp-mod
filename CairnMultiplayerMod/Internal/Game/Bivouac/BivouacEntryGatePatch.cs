using System;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Diagnostics;
using CairnMultiplayerMod.Internal.Game;
using CairnMultiplayerMod.Internal.Game.Players;
using CairnMultiplayerMod.Internal.Networking;
using HarmonyLib;
using Il2CppTheGameBakers.Cairn;
using UnityEngine;

namespace CairnMultiplayerMod.Internal.Game.Bivouac;

/// <summary>
/// Rope Team does not start a bivouac from the rest interaction until the other
/// climber is at that camp. The save on the same object still runs. Pass-out and
/// story entry call <c>BivouacManager.EnterBivouac</c> directly and are not patched.
/// </summary>
internal static class BivouacEntryGatePatch
{
    internal const string MessageId = "bivouac.wait-partner";
    internal const string WaitText = "Wait for your partner.";
    private const float NoticeSeconds = 4f;

    private static readonly HarmonyLib.Harmony Harmony = new("CairnMultiplayerMod.BivouacEntry");
    private static bool _installed;
    private static float _nextHeldRestLogAt;
    private static HudAdapter _hud;
    private static Func<NetworkManager> _network;
    private static Func<string> _localScene;
    private static Func<bool> _ropeTeamSession = () => false;

    internal static void Bind(
        HudAdapter hud,
        Func<NetworkManager> network,
        Func<string> localScene,
        Func<bool> ropeTeamSession)
    {
        _hud = hud;
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _localScene = localScene ?? throw new ArgumentNullException(nameof(localScene));
        _ropeTeamSession = ropeTeamSession ?? throw new ArgumentNullException(nameof(ropeTeamSession));
    }

    public static void Install()
    {
        if (_installed) return;
        try
        {
            PatchEnter(typeof(BivouacInteractionProvider));
            PatchEnter(typeof(BivouacGroundInteractionProvider));
            PatchEnter(typeof(BivouacWallInteractionProvider));
            _installed = true;
            ModLog.Info("[Bivouac] Rope Team waits for both climbers before resting.");
        }
        catch (Exception ex)
        {
            Harmony.UnpatchSelf();
            _installed = false;
            ModLog.Warning("[Bivouac] Could not hold the bivouac for both climbers: " + ex.Message);
        }
    }

    public static void Uninstall()
    {
        Harmony.UnpatchSelf();
        _installed = false;
        _hud?.HideMessage(MessageId);
    }

    private static void PatchEnter(Type type)
    {
        var method = AccessTools.Method(type, nameof(BivouacInteractionProvider.Interact_Bivouac));
        if (method == null || method.DeclaringType != type)
            throw new MissingMethodException(type.Name, nameof(BivouacInteractionProvider.Interact_Bivouac));
        Harmony.Patch(method, prefix: new HarmonyMethod(typeof(BivouacEntryGatePatch), nameof(BlockUntilPartnerArrives)));
    }

    private static bool BlockUntilPartnerArrives(BivouacInteractionProvider __instance)
    {
        if (__instance == null || !_ropeTeamSession() || PartnersAreHere(__instance, out var away))
        {
            _hud?.HideMessage(MessageId);
            RememberCamp(__instance);
            return true;
        }

        _hud?.ShowMessage(MessageId, WaitText, NoticeSeconds);
        LogHeldRest(away);
        return false;
    }

    private static bool PartnersAreHere(BivouacInteractionProvider camp, out string away)
    {
        away = null;
        var network = _network?.Invoke();
        if (network == null) return true;

        var stillOut = 0;
        var atCamp = 0;
        var now = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;
        foreach (var pair in network.RemotePlayers)
        {
            var player = pair.Value;
            if (player == null || player.Id == network.LocalPlayerId || PracticePartner.Is(player.Id))
                continue;
            if (!BivouacEntryPolicy.IsStillOut(player.State)) continue;

            stillOut++;
            var fresh = BivouacEntryPolicy.PoseIsFresh(player.LastUpdateTime, now);
            var sameScene = SameScene(player.SceneName);
            // Animation frames overwrite X/Y/Z with their capture root. The presence point
            // is where the climber stands, the same point the clip range reads.
            var standing = network.TryGetLinkPosition(player.Id, out var x, out var y, out var z);
            var inReach = fresh && sameScene && standing && InReach(camp, x, y, z);
            if (BivouacEntryPolicy.IsAtThisCamp(player.State, fresh, sameScene, inReach))
            {
                atCamp++;
                continue;
            }

            var reason = WhyAway(player, fresh, sameScene, standing, new Vector3(x, y, z));
            away = away == null ? reason : away + "; " + reason;
        }

        return BivouacEntryPolicy.MayEnter(ropeTeamSession: true, stillOut, atCamp);
    }

    /// <summary>The first test a partner left outside fails, so a held rest can be read in the log.</summary>
    private static string WhyAway(RemotePlayer player, bool fresh, bool sameScene, bool standing, Vector3 presence)
    {
        var who = "player " + player.Id;
        if (player.State != PlayerState.InGame) return $"{who} is {player.State}";
        if (!fresh) return $"{who} has no fresh pose";
        if (!sameScene) return $"{who} is in scene '{player.SceneName}'";
        if (!standing) return $"{who} has no presence point";
        return LocalPlayerInterop.TryGetPose(out var local, out _)
            ? $"{who} is outside the camp, {Vector3.Distance(local, presence):0.0} m from you"
            : $"{who} is outside the camp";
    }

    /// <summary>Once per notice, because a player may press rest again and again.</summary>
    private static void LogHeldRest(string away)
    {
        if (Time.unscaledTime < _nextHeldRestLogAt) return;
        _nextHeldRestLogAt = Time.unscaledTime + NoticeSeconds;
        ModLog.Info("[Bivouac] Rest held: " + away);
    }

    private static bool SameScene(string partnerScene)
    {
        var local = _localScene?.Invoke();
        return !string.IsNullOrEmpty(local)
               && !string.IsNullOrEmpty(partnerScene)
               && string.Equals(local, partnerScene, StringComparison.Ordinal);
    }

    /// <summary>
    /// The camp's own colliders are the reach volume. A position query that runs
    /// while the local climber is already in reach cannot be told from a check of
    /// that climber, so it is only the fallback when the volume is missing.
    /// </summary>
    private static bool InReach(BivouacInteractionProvider camp, float x, float y, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return false;
        try
        {
            return BivouacVolume.Contains(camp, new Vector3(x, y, z));
        }
        catch (Exception exception)
        {
            ModLog.SuppressedException("bivouac.entry-reach", exception);
            return false;
        }
    }

    /// <summary>The mountain marker of the camp being entered. A failed read must not block the rest.</summary>
    private static void RememberCamp(BivouacInteractionProvider camp)
    {
        if (camp == null) return;
        try { BivouacVolume.Remember(camp.transform.position); }
        catch (Exception exception) { ModLog.SuppressedException("bivouac.remember-camp", exception); }
    }
}
