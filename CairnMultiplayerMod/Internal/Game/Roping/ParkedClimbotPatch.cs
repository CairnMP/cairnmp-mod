using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using HarmonyLib;
using Il2Cpp;
using Il2CppTheGameBakers.Cairn;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// Climbot is switched off while its climber is tied, but Cairn still turns to it. It stays
/// frozen in whatever it was doing, so it reports itself ready to the piton check. It also
/// stops answering its climber's mode changes: on standing up, Climbot would start a
/// coroutine on its inactive object, and the exception would escape into the climber's own
/// mode change. A respawn after a fall or the wake-up after passing out then never finishes,
/// and the screen stays black. The same goes for any other order, such as a recall: a
/// switched-off Climbot keeps its state. Nor does a tied climber's Climbot start collecting,
/// since the collection is stopped while they are tied and Cairn would be left waiting on it.
/// </summary>
internal static class ParkedClimbotPatch
{
    private static readonly HarmonyLib.Harmony Harmony = new("CairnMultiplayerMod.ParkedClimbot");
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        try
        {
            var status = AccessTools.Method(typeof(RobotPawnController), nameof(RobotPawnController.GetClimbotStatus))
                         ?? throw new MissingMethodException(nameof(RobotPawnController), nameof(RobotPawnController.GetClimbotStatus));
            var modeChange = AccessTools.Method(typeof(RobotPawnController), nameof(RobotPawnController.OnModeChange))
                             ?? throw new MissingMethodException(nameof(RobotPawnController), nameof(RobotPawnController.OnModeChange));
            var goToState = AccessTools.Method(typeof(RobotPawnController), nameof(RobotPawnController.GoToState))
                            ?? throw new MissingMethodException(nameof(RobotPawnController), nameof(RobotPawnController.GoToState));
            Harmony.Patch(status, postfix: new HarmonyMethod(typeof(ParkedClimbotPatch), nameof(ReportReady)));
            // Prefixes, because the first step of each is what throws.
            Harmony.Patch(modeChange, prefix: new HarmonyMethod(typeof(ParkedClimbotPatch), nameof(IgnoreModeChange)));
            Harmony.Patch(goToState, prefix: new HarmonyMethod(typeof(ParkedClimbotPatch), nameof(HoldState)));
            _installed = true;
        }
        catch (Exception ex)
        {
            Harmony.UnpatchSelf();
            ModLog.Warning("[Rope] Parked Climbot hook unavailable: " + ex.Message);
        }
    }

    public static void Uninstall()
    {
        Harmony.UnpatchSelf();
        _installed = false;
    }

    private static void ReportReady(RobotPawnController __instance, ref ClimbotStatus __result)
    {
        if (__result != ClimbotStatus.Ready && RopeInterop.IsParkedClimbot(__instance.Pointer))
            __result = ClimbotStatus.Ready;
    }

    private static bool IgnoreModeChange(RobotPawnController __instance)
        => !RopeInterop.IsParkedClimbot(__instance.Pointer);

    private static bool HoldState(RobotPawnController __instance, RobotPawnController.State nextState)
    {
        if (RopeInterop.IsParkedClimbot(__instance.Pointer)) return false;
        return nextState is not (RobotPawnController.State.RecoveringQuickdraw
                   or RobotPawnController.State.RecoverPendingQuickdraw)
               || !PitonRecoverySession.SuppressesClimbot;
    }
}
