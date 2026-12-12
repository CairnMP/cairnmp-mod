using CairnMultiplayerMod.Internal.Game.Roping;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class ClimbModulePolicyTests
{
    [Fact]
    public void ModuleNamesMapOntoAKindOfMovement()
    {
        Assert.Equal(ClimbModuleKind.Mantling, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleMantlingV2"));
        Assert.Equal(ClimbModuleKind.SecuredFalling, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleSecuredFalling"));
        Assert.Equal(ClimbModuleKind.Falling, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleFalling"));
        Assert.Equal(ClimbModuleKind.Other, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleIdle"));
        Assert.Equal(ClimbModuleKind.Wall, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleReaching"));
        Assert.Equal(ClimbModuleKind.Other, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleGetDownFromWall"));
        Assert.Equal(ClimbModuleKind.Other, ClimbModulePolicy.Classify("ClimbingV2PawnControllerModuleJumpDownFromWall"));
        Assert.Equal(ClimbModuleKind.Other, ClimbModulePolicy.Classify(null));
    }
}
