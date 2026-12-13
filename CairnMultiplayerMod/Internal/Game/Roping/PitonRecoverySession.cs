using System;
using CairnMultiplayer.Shared;
using CairnMultiplayerMod.Internal.Game;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>
/// Rope Team sessions offer nearby piton pickup, and stop Climbot collecting while its
/// climber is tied.
/// </summary>
internal static class PitonRecoverySession
{
    internal const string MessageId = "rope.piton-recover";
    internal const string TakeKeyName = "P";
    internal const string TakeCue = "Tap";
    internal const string TakeText = "Take piton";
    internal const string PassText = "Pass piton";
    internal const string BagFullText = "Backpack is full";
    internal const string TakeId = "piton";
    private const string TakeGamepad = "<Gamepad>/dpad/up";

    private static Func<bool> _teamPitonRules;
    private static HudAdapter _hud;

    /// <summary>The session's piton rules are on: pickup by hand is offered.</summary>
    internal static bool TeamPitonRules => _teamPitonRules?.Invoke() == true;

    internal static bool SuppressesClimbot => PitonReturn.ClimbotStandsDown(TeamPitonRules,
        RopeChainRules.IsTied(RopeTeamRoles.LocalPlayerId, RopeLinkState.Links));

    internal static void Bind(Func<bool> teamPitonRules, HudAdapter hud)
    {
        _teamPitonRules = teamPitonRules ?? throw new ArgumentNullException(nameof(teamPitonRules));
        _hud = hud ?? throw new ArgumentNullException(nameof(hud));
    }

    internal static void Show(string text) => _hud?.ShowMessage(MessageId, text, 0.35f);

    internal static void Hide() => _hud?.HideMessage(MessageId);

    /// <summary>The take offer is Cairn's control tip. A full bag stays a plain message.</summary>
    internal static void ShowTip(string label)
    {
        Hide();
        RopeClipPrompt.Tick(TakeId, true, label, TakeCue,
            "<Keyboard>/" + TakeKeyName.ToLowerInvariant(), TakeGamepad);
    }

    internal static void HideTip()
    {
        RopeClipPrompt.Hide(TakeId);
        Hide();
    }
}
