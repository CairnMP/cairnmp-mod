using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using HarmonyLib;
using Il2Cpp;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// Lets an untie drop a climber who is dangling on the rope. Leaving a rope hang calls
/// OnModuleStop, which null-references once the module's rope is gone, so that one stop is
/// skipped while the untie starts the fall.
/// </summary>
internal static class RopeTeamFallPatch
{
    private static readonly HarmonyLib.Harmony Harmony = new("CairnMultiplayerMod.RopeTeam");
    private static readonly Type[] RopeHangModules =
    {
        typeof(ClimbingV2PawnControllerModuleRappelAscendRopeHangIdle),
        typeof(ClimbingV2PawnControllerModuleAbseil),
        typeof(ClimbingV2PawnControllerModuleAbseiling),
        typeof(ClimbingV2PawnControllerModuleRappel),
        typeof(ClimbingV2PawnControllerModuleRopeAscending),
    };

    private static bool _installed;
    private static int _suppressStop;

    public static void Install()
    {
        if (_installed) return;
        try
        {
            var skip = new HarmonyMethod(typeof(RopeTeamFallPatch), nameof(SkipBrokenStop));
            foreach (var module in RopeHangModules)
            {
                var stop = AccessTools.Method(module, "OnModuleStop");
                if (stop == null) continue;
                Harmony.Patch(stop, prefix: skip);
            }

            _installed = true;
        }
        catch (Exception ex)
        {
            Harmony.UnpatchSelf();
            ModLog.Warning("[RopeTeam] Rope-hang drop hook unavailable: " + ex.Message);
        }
    }

    public static void Uninstall()
    {
        Harmony.UnpatchSelf();
        _installed = false;
    }

    /// <summary>
    /// Drop a climber who is dangling on the rope. OnModuleStop is skipped for this call.
    /// The falling module has to be entered by Cairn's own call, which records the reason.
    /// Assigning it directly is an invalid fall and leaves the climber standing.
    /// </summary>
    internal static void FallOffRope(ClimbingV2PawnController pawn)
    {
        _suppressStop++;
        try
        {
            RopeInterop.StartUnsecuredFall(pawn, FallReason.Voluntary);
        }
        finally
        {
            _suppressStop--;
        }
    }

    private static bool SkipBrokenStop() => _suppressStop == 0;
}
