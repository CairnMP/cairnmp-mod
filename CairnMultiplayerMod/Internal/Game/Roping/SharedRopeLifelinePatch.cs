using System;
using CairnMultiplayerMod.Internal.Diagnostics;
using HarmonyLib;
using Il2Cpp;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// Cairn's shared-rope mode secures the climber at the far end of a segment with the
/// lifeline of the segment's owner. Its belay, its secured fall and its piton placement all
/// read the lifeline through the virtual <see cref="Harness.Lifeline"/> getter. Outside a
/// netplay room that getter returns the climber's own lifeline, so this postfix hands back
/// the owner's ghost lifeline for the local harness while it is tied that way. Ghost
/// harnesses override the getter with their own code and never reach this one.
/// </summary>
internal static class SharedRopeLifelinePatch
{
    private static readonly HarmonyLib.Harmony Harmony = new("CairnMultiplayerMod.SharedRopeLifeline");
    private static bool _installed;
    private static IntPtr _harness;
    private static Lifeline _target;

    public static void Install()
    {
        if (_installed) return;
        try
        {
            var getter = AccessTools.PropertyGetter(typeof(Harness), nameof(Harness.Lifeline))
                         ?? throw new MissingMethodException(nameof(Harness), nameof(Harness.Lifeline));
            Harmony.Patch(getter, postfix: new HarmonyMethod(typeof(SharedRopeLifelinePatch), nameof(AnswerWithOwnerLifeline)));
            _installed = true;
        }
        catch (Exception ex)
        {
            Harmony.UnpatchSelf();
            ModLog.Warning("[Rope] Shared-rope lifeline hook unavailable: " + ex.Message);
        }
    }

    public static void Uninstall()
    {
        Harmony.UnpatchSelf();
        _installed = false;
        ClearRedirect();
    }

    internal static void Redirect(Harness harness, Lifeline owner)
    {
        if (harness == null || owner == null)
        {
            ClearRedirect();
            return;
        }

        if (_harness == harness.Pointer && _target?.Pointer == owner.Pointer) return;
        _harness = harness.Pointer;
        _target = owner;
        ModLog.Info("[Rope] This climber is secured by the lifeline of the climber they are tied behind.");
    }

    internal static void ClearRedirect()
    {
        var wasRedirected = _harness != IntPtr.Zero;
        _harness = IntPtr.Zero;
        _target = null;
        if (wasRedirected) ModLog.Info("[Rope] This climber is secured by their own lifeline again.");
    }

    private static void AnswerWithOwnerLifeline(Harness __instance, ref Lifeline __result)
    {
        if (_harness == IntPtr.Zero || __instance.Pointer != _harness) return;
        // A ghost destroyed under the tie must never be handed to Cairn.
        if (_target == null)
        {
            _harness = IntPtr.Zero;
            _target = null;
            return;
        }

        __result = _target;
    }
}
