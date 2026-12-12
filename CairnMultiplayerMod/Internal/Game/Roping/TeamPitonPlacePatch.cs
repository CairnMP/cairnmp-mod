using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using HarmonyLib;
using Il2Cpp;
using Il2CppTheGameBakers.Cairn.Netplay;
using Il2CppTheGameBakers.Cairn.UI;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// In Rope Team, once a tie has been made, a tied climber places pitons only while they are
/// the highest on their rope, as in Cairn's own shared-rope mode. A free climber places as
/// usual. Cairn asks <see cref="SharedRopeGamemode.IsLocalClientRopeHead"/> before it arms
/// a piton for a climber without Climbot; outside a netplay room that answer is always
/// false, so it is answered from the rope here. The piton menu entry and the gear item are
/// the two ways in, and both are refused for a climber who may not place. Cairn's own
/// piton check takes its reason as an out parameter and is not patched.
/// </summary>
internal static class TeamPitonPlacePatch
{
    private static readonly HarmonyLib.Harmony Harmony = new("CairnMultiplayerMod.TeamPitonPlace");
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        try
        {
            var head = AccessTools.Method(typeof(SharedRopeGamemode), nameof(SharedRopeGamemode.IsLocalClientRopeHead))
                       ?? throw new MissingMethodException(nameof(SharedRopeGamemode), nameof(SharedRopeGamemode.IsLocalClientRopeHead));
            var menu = AccessTools.Method(typeof(CrossMenuAddPitonAction), nameof(CrossMenuAddPitonAction.IsAvailable))
                       ?? throw new MissingMethodException(nameof(CrossMenuAddPitonAction), nameof(CrossMenuAddPitonAction.IsAvailable));
            var gearBag = AccessTools.Method(typeof(ClimbingGearItem), nameof(ClimbingGearItem.CanUse), new[] { typeof(InventoryDataBase) })
                          ?? throw new MissingMethodException(nameof(ClimbingGearItem), nameof(ClimbingGearItem.CanUse));
            var gearItem = AccessTools.Method(typeof(ClimbingGearItem), nameof(ClimbingGearItem.CanUse), new[] { typeof(InventoryItemData) })
                           ?? throw new MissingMethodException(nameof(ClimbingGearItem), nameof(ClimbingGearItem.CanUse));
            Harmony.Patch(head, prefix: new HarmonyMethod(typeof(TeamPitonPlacePatch), nameof(AnswerRopeHead)));
            var refuse = new HarmonyMethod(typeof(TeamPitonPlacePatch), nameof(RefuseBelowTheHead));
            Harmony.Patch(menu, postfix: refuse);
            Harmony.Patch(gearBag, postfix: refuse);
            Harmony.Patch(gearItem, postfix: refuse);
            _installed = true;
        }
        catch (Exception ex)
        {
            Harmony.UnpatchSelf();
            ModLog.Warning("[RopeTeam] Piton placement hook unavailable: " + ex.Message);
        }
    }

    public static void Uninstall()
    {
        Harmony.UnpatchSelf();
        _installed = false;
    }

    private static bool AnswerRopeHead(ref bool __result)
    {
        if (!RopeTeamRoles.InRopeTeam || !RopeTeamRoles.RulesArmed) return true;
        __result = RopeTeamRoles.AllowsPlacement;
        return false;
    }

    private static void RefuseBelowTheHead(ref bool __result)
    {
        if (__result && !RopeTeamRoles.AllowsPlacement) __result = false;
    }
}
