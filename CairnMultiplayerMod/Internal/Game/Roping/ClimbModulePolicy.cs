using System;

namespace CairnMultiplayerMod.Internal.Game.Roping;

/// <summary>What the local climb module is doing. Wall modules are still on the rock.</summary>
internal enum ClimbModuleKind
{
    Other = 0,
    Mantling,
    GetUpFromClimb,
    Falling,
    SecuredFalling,
    Wall,
}

/// <summary>Reads Cairn's climb module class name as a kind of movement.</summary>
internal static class ClimbModulePolicy
{
    internal static ClimbModuleKind Classify(string typeName)
    {
        if (string.IsNullOrEmpty(typeName)) return ClimbModuleKind.Other;
        if (typeName.Contains("Mantling", StringComparison.Ordinal)) return ClimbModuleKind.Mantling;
        if (typeName.Contains("GetUpFromClimb", StringComparison.Ordinal)) return ClimbModuleKind.GetUpFromClimb;
        if (typeName.Contains("SecuredFalling", StringComparison.Ordinal)) return ClimbModuleKind.SecuredFalling;
        if (typeName.Contains("Falling", StringComparison.Ordinal)) return ClimbModuleKind.Falling;
        // Idle after a mantle is not the wall. Reaching and the other wall modules are.
        if (typeName.Contains("Reaching", StringComparison.Ordinal)
            || typeName.Contains("Hang", StringComparison.Ordinal)
            || typeName.Contains("Dyno", StringComparison.Ordinal)
            || typeName.Contains("Piton", StringComparison.Ordinal)
            || typeName.Contains("Rest", StringComparison.Ordinal)
            || typeName.Contains("Rappel", StringComparison.Ordinal)
            || typeName.Contains("Abseil", StringComparison.Ordinal))
            return ClimbModuleKind.Wall;
        return ClimbModuleKind.Other;
    }
}
