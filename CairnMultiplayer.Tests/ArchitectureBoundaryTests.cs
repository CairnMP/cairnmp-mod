#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CairnMultiplayerMod.Tests;

public sealed class ArchitectureBoundaryTests
{
    private static readonly string ProjectDirectory = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CairnMultiplayerMod"));

    [Fact]
    public void FeaturesContainOnlyFeatureDeclarations()
    {
        var files = SourceFilesUnder("Features").ToArray();

        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, file => !file.EndsWith("Feature.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void EngineInteropLivesOnlyInInternalOrBootstrap()
    {
        var violations = new List<string>();
        foreach (var file in SourceFilesUnder(string.Empty))
        {
            var relative = Path.GetRelativePath(ProjectDirectory, file);
            if (relative.StartsWith("Internal" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith("Bootstrap" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;

            var source = File.ReadAllText(file);
            if (ContainsEngineUsing(source)) violations.Add(relative);
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void GameApiContainsOnlySafeContractsAndFacades()
    {
        var violations = SourceFilesUnder("GameApi")
            .Where(file =>
            {
                var source = File.ReadAllText(file);
                return ContainsEngineUsing(source)
                       || source.Contains("CairnMultiplayerMod.Internal", StringComparison.Ordinal)
                       || source.Contains("Mod.Instance", StringComparison.Ordinal)
                       || source.Contains("Mod.Log", StringComparison.Ordinal);
            })
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void InternalNamespaceExportsNoPublicTypes()
    {
        var publicType = new Regex(
            @"^\s*public\s+(?:(?:sealed|static|partial|abstract)\s+)*(?:class|interface|struct|enum|record)\s+",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        var violations = SourceFilesUnder("Internal")
            .Where(file => publicType.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void VoiceOrchestrationDependsOnThePlatformBackendBoundary()
    {
        var source = File.ReadAllText(Path.Combine(
            ProjectDirectory, "Internal", "Game", "Voice", "VoiceAdapter.cs"));

        Assert.Contains("VoiceAudioBackend", source, StringComparison.Ordinal);
        Assert.DoesNotContain("WindowsVoiceCapture", source, StringComparison.Ordinal);
        Assert.DoesNotContain("WindowsVoiceOutput", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PacketDispatcherDoesNotApplyGameOrTransportDetails()
    {
        var source = File.ReadAllText(Path.Combine(
            ProjectDirectory, "Internal", "Networking", "NetworkManager.PacketDispatch.cs"));

        Assert.DoesNotContain("using Unity", source, StringComparison.Ordinal);
        Assert.DoesNotContain("using CairnMultiplayerMod.Internal.Game", source, StringComparison.Ordinal);
        Assert.DoesNotContain(".Deserialize(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void NetworkingDoesNotDependOnGameUiOrBootstrap()
    {
        var violations = SourceFilesUnder(Path.Combine("Internal", "Networking"))
            .Where(file =>
            {
                var source = File.ReadAllText(file);
                return source.Contains("CairnMultiplayerMod.Internal.Game", StringComparison.Ordinal)
                       || source.Contains("CairnMultiplayerMod.Internal.UI", StringComparison.Ordinal)
                       || source.Contains("CairnMultiplayerMod.Framework", StringComparison.Ordinal)
                       || source.Contains("CairnMultiplayerMod.GameApi", StringComparison.Ordinal)
                       || source.Contains("using Unity", StringComparison.Ordinal)
                       || Regex.IsMatch(source, @"\bMod\.", RegexOptions.CultureInvariant);
            })
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void PublicManagedApiContainsNoEngineDependencies()
    {
        var violations = SourceFilesUnder("Api")
            .Where(file => ContainsEngineUsing(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void DiagnosticsNeverTransmitDataOrCreateMachineIdentifiers()
    {
        var forbidden = new[]
        {
            "System.Net.Http",
            "System.Net.Sockets",
            "HttpClient",
            "WebClient",
            "WebRequest",
            "PostAsync",
            "/v1/crashes",
            "Environment.MachineName",
            "Environment.UserName",
        };
        var violations = SourceFilesUnder(Path.Combine("Internal", "Diagnostics"))
            .Where(file =>
            {
                var source = File.ReadAllText(file);
                return forbidden.Any(value => source.Contains(value, StringComparison.Ordinal));
            })
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void RuntimeLayersDoNotReachThroughBootstrapSingletons()
    {
        var protectedDirectories = new[] { "Framework", "GameApi", "Internal" };
        var forbidden = new Regex(
            @"\bMod\.(?:Instance|Log|LogDebug)\b",
            RegexOptions.CultureInvariant);
        var violations = protectedDirectories
            .SelectMany(SourceFilesUnder)
            .Where(file => forbidden.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void FrameworkDoesNotDependOnBootstrap()
    {
        var violations = SourceFilesUnder("Framework")
            .Where(file => File.ReadAllText(file).Contains(
                "CairnMultiplayerMod.Bootstrap", StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(ProjectDirectory, file))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void EveryRegisteredGamePatchHasAnUninstallPath()
    {
        var registry = File.ReadAllText(Path.Combine(
            ProjectDirectory, "Internal", "Game", "GamePatchRegistry.cs"));
        var modules = Regex.Matches(registry, @"new\([^\r\n]+?,\s*(\w+)\.Uninstall\)")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(modules);
        foreach (var module in modules)
        {
            var sources = SourceFilesUnder("Internal")
                .Select(File.ReadAllText)
                .Where(source => Regex.IsMatch(source, $@"\bclass\s+{Regex.Escape(module)}\b",
                    RegexOptions.CultureInvariant))
                .ToArray();

            Assert.Contains(sources, source => source.Contains($"class {module}", StringComparison.Ordinal));
            Assert.Contains(sources, source => source.Contains("void Uninstall(", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void RopeTeamUsesCairnsSharedRopeBuildingBlocks()
    {
        var shared = ReadGameSource("Roping", "RopeInterop.SharedRope.cs");
        var lifelinePatch = ReadGameSource("Roping", "SharedRopeLifelinePatch.cs");
        var pitons = ReadGameSource("Roping", "RopeInterop.Pitons.cs");
        var couple = ReadGameSource("Roping", "RopeCoupleController.cs");
        var fall = ReadGameSource("Roping", "RopeInterop.Fall.cs");
        var fallPolicy = ReadGameSource("Roping", "PartnerFallPenalty.cs");
        var dropPatch = ReadGameSource("Roping", "RopeTeamFallPatch.cs");
        var registry = ReadGameSource("GamePatchRegistry.cs");

        // A segment is a real Cairn rope: the owner's multiplayer rope, or the ghost's own,
        // tied End to the owner's harness and Begin to the next climber's, kept taut by
        // Cairn's own length call. Nothing pushes a pawn or draws a rope of its own.
        Assert.Contains("netplayExtraRope", shared, StringComparison.Ordinal);
        Assert.Contains("RopeSide.End", shared, StringComparison.Ordinal);
        Assert.Contains("RopeSide.Begin", shared, StringComparison.Ordinal);
        Assert.Contains("RequestSetLength(0f, false, false)", MethodBody(shared, "private static void MaintainSegments("), StringComparison.Ordinal);
        Assert.Contains("FollowGhostSkeleton(", MethodBody(shared, "private static void MaintainSegments("), StringComparison.Ordinal);
        Assert.Contains("associatedRobotPawn", shared, StringComparison.Ordinal);
        Assert.Matches(@"\.securingRope\s*=(?!=)", MethodBody(shared, "private static void AttachSegment("));
        Assert.Matches(@"\.securingRope\s*=(?!=)", MethodBody(shared, "private static void DetachSegment("));

        // The climber at the far end is secured by the owner's lifeline through Cairn's own
        // virtual getter, as in Cairn's mode. Only the local harness is answered.
        Assert.Contains("AccessTools.PropertyGetter(typeof(Harness), nameof(Harness.Lifeline))", lifelinePatch, StringComparison.Ordinal);
        Assert.Contains("postfix:", lifelinePatch, StringComparison.Ordinal);
        Assert.Contains("__instance.Pointer != _harness", MethodBody(lifelinePatch, "private static void AnswerWithOwnerLifeline("), StringComparison.Ordinal);
        Assert.Contains("SharedRopeLifelinePatch.Install", registry, StringComparison.Ordinal);
        Assert.Contains("SharedRopeLifelinePatch.Uninstall", registry, StringComparison.Ordinal);

        // A piton is clipped on, and taken off, the securing rope of the lifeline it is on.
        Assert.Contains("RequestAddQuickdraw(", MethodBody(pitons, "private static void ClipOnSecuringRope("), StringComparison.Ordinal);
        var removal = MethodBody(pitons, "private static bool TryRemoveFromLifeline(");
        Assert.Contains("ExternalRemoveQuickdraw(", removal, StringComparison.Ordinal);
        Assert.Contains("lifeline.RemovePiton(", removal, StringComparison.Ordinal);
        Assert.DoesNotContain("DetachPiton(", pitons, StringComparison.Ordinal);
        var saveFlags = MethodBody(pitons, "private static void EnsureRemotePitonSaveFlags(");
        Assert.Contains("canBePickedUp = true", saveFlags, StringComparison.Ordinal);
        Assert.Contains("isPartOfPrefab = false", saveFlags, StringComparison.Ordinal);
        Assert.DoesNotContain("UpdatePlacedPitonClimbingSetting", saveFlags, StringComparison.Ordinal);
        Assert.Contains("EnsureRemotePitonSaveFlags(", MethodBody(pitons, "private static bool TrySpawnPiton("), StringComparison.Ordinal);

        // Only the segment code hands Cairn a securing rope.
        foreach (var source in new[] { pitons, couple, fall, fallPolicy, lifelinePatch })
            Assert.DoesNotMatch(@"\.securingRope\s*=(?!=)", source);

        var rope = shared + lifelinePatch + pitons + couple + fall + dropPatch;
        Assert.DoesNotContain(".AddForce(", rope, StringComparison.Ordinal);
        Assert.DoesNotContain(".velocity", rope, StringComparison.Ordinal);
        Assert.DoesNotContain("LineRenderer>(", rope, StringComparison.Ordinal);
        Assert.DoesNotContain("typeof(LogicalRope)", dropPatch, StringComparison.Ordinal);

        Assert.Contains("ToFallingModuleUnsecure", fall, StringComparison.Ordinal);
        Assert.Contains("SetStaminaRatio(1f)", fall, StringComparison.Ordinal);
        Assert.DoesNotContain("FallUnsecuredWithPartner", fall, StringComparison.Ordinal);
        Assert.DoesNotContain("lockClimberTimer", fall, StringComparison.Ordinal);
        Assert.DoesNotContain("IsLocomotionBlocked", fall, StringComparison.Ordinal);
        Assert.Contains("StartUnsecuredFall", pitons, StringComparison.Ordinal);
        var bracePatch = ReadGameSource("Roping", "BracePatch.cs");
        Assert.Contains("MoveCapsule", bracePatch, StringComparison.Ordinal);
        Assert.Contains("walkInputSqrDeadZone", bracePatch, StringComparison.Ordinal);
        Assert.Contains("StartReachingWithLimb", bracePatch, StringComparison.Ordinal);
        Assert.Contains("CanStartReaching", bracePatch, StringComparison.Ordinal);
        Assert.Contains("InputRequestDynoJump", bracePatch, StringComparison.Ordinal);
        Assert.Contains("UpdateReachSmoothedInput", bracePatch, StringComparison.Ordinal);
        Assert.DoesNotContain("ShouldSolveBodyMove", bracePatch, StringComparison.Ordinal);
        Assert.Contains("UpdateBodyPosition", bracePatch, StringComparison.Ordinal);
        Assert.Contains("LedgeWalkingState", bracePatch, StringComparison.Ordinal);
        Assert.DoesNotContain("ClimbingV2PawnControllerModuleHangIdle", bracePatch, StringComparison.Ordinal);
        Assert.DoesNotContain("lockClimberTimer", bracePatch, StringComparison.Ordinal);
        Assert.DoesNotContain("IsLocomotionBlocked", bracePatch, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\.securingRope\s*=(?!=)", bracePatch);
        Assert.DoesNotContain("AddForce", bracePatch, StringComparison.Ordinal);
        Assert.DoesNotContain(".velocity", bracePatch, StringComparison.Ordinal);
        Assert.Contains("BracePatch.Install", registry, StringComparison.Ordinal);
        Assert.Contains("BracePatch.Uninstall", registry, StringComparison.Ordinal);
        var unanchored = MethodBody(couple, "private void TickUnanchoredFall(");
        Assert.Contains("PawnStateType.Falling", unanchored, StringComparison.Ordinal);
        Assert.Contains("FallUnsecuredWithPartner", unanchored, StringComparison.Ordinal);
        Assert.Contains("SegmentHasPitons", unanchored, StringComparison.Ordinal);
        Assert.DoesNotContain("OffBelay", unanchored, StringComparison.Ordinal);

        // A climber on the ground goes down through Cairn's own fall from standing.
        Assert.Contains("UnanchoredFallPolicy.React(", unanchored, StringComparison.Ordinal);
        Assert.Contains("PullOffFeet()", unanchored, StringComparison.Ordinal);
        Assert.Contains(".TriggerFall(", MethodBody(pitons, "internal static void PullOffFeet("), StringComparison.Ordinal);

        // The ghosts' ropes and pitons come down before any ghost is destroyed.
        var ghosts = ReadGameSource("Players", "RemotePlayerManager.cs");
        Assert.Contains("RopeInterop.LetGoOfGhosts()", MethodBody(ghosts, "public static void ClearAll()"), StringComparison.Ordinal);
        Assert.Contains("RopeInterop.LetGoOfGhost(id)", MethodBody(ghosts, "public static void OnPlayerLeft(int id)"), StringComparison.Ordinal);
    }

    [Fact]
    public void TeamRopeLengthIsCairnsOwn()
    {
        var roping = Path.Combine(ProjectDirectory, "Internal", "Game", "Roping");
        var shared = ReadGameSource("Roping", "RopeInterop.SharedRope.cs");
        var registry = ReadGameSource("GamePatchRegistry.cs");

        // The segment is Cairn's rope at Cairn's shared-rope length. Nothing answers Cairn's
        // own rope checks in its place.
        Assert.Contains("SharedRopeGamemode.SettingsType.Default.ropeLengthMeters", shared, StringComparison.Ordinal);
        Assert.Contains("MaxLengthMeters = maximum", MethodBody(shared, "private static void AttachSegment("), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(roping, "RopeLengthPatch.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "RopeLengthReadout.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "RopeLengthPolicy.cs")));
        Assert.DoesNotContain("RopeLength", registry, StringComparison.Ordinal);
        foreach (var file in Directory.EnumerateFiles(roping, "*.cs"))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("nameof(Harness.IsSecured)", source, StringComparison.Ordinal);
            Assert.DoesNotContain("nameof(Harness.GetRopeDirectionOnHarness)", source, StringComparison.Ordinal);
            Assert.DoesNotContain("nameof(Harness.LifelineCanGoToward)", source, StringComparison.Ordinal);
            Assert.DoesNotContain("nameof(Harness.GetRemainingSecuringRopeDistanceOnLifeline)", source, StringComparison.Ordinal);
        }

        var practice = ReadGameSource("Players", "PracticePartnerController.cs");
        Assert.Contains("GenerateCurrentClimbModeSetup",
            MethodBody(practice, "private static ClimbingV2PawnController.ClimbingModeSetup CaptureClimb()"), StringComparison.Ordinal);
        Assert.Contains("ApplyClimbModeSetup", MethodBody(practice, "private static bool TryRestoreClimb("), StringComparison.Ordinal);
        Assert.Contains("TryTurnPracticeTie()", MethodBody(practice, "private static void SwitchPlaces("), StringComparison.Ordinal);
    }

    [Fact]
    public void ClimbotRopeStaysOff()
    {
        var source = ReadGameSource("Roping", "ClimbotRopePatch.cs");
        var shared = ReadGameSource("Roping", "RopeInterop.SharedRope.cs");
        var ghosts = ReadGameSource("Players", "RemotePlayerManager.cs");
        var registry = ReadGameSource("GamePatchRegistry.cs");
        var bootstrap = File.ReadAllText(Path.Combine(ProjectDirectory, "Bootstrap", "Mod.cs"));
        var bivouac = ReadGameSource("Bivouac", "BivouacSyncGate.cs");

        // A tied climber's Climbot steps aside, as in Cairn's mode, and comes back on a full untie,
        // once its climber stands on the wall or on the ground.
        var reconcile = MethodBody(shared, "private static bool ReconcileSegments(");
        Assert.Contains("ParkClimbot()", reconcile, StringComparison.Ordinal);
        Assert.Contains("_climbotOwesBelay = true", reconcile, StringComparison.Ordinal);
        Assert.Contains("UnparkClimbot()", MethodBody(shared, "internal static void ReturnBelayToClimbot()"), StringComparison.Ordinal);
        Assert.Contains("SetActive(false)", MethodBody(shared, "private static void ParkClimbot()"), StringComparison.Ordinal);

        // Back from the tie, Climbot takes the pitons left up there through Cairn's own clip.
        Assert.Contains("ReturnBelayToClimbot()", MethodBody(shared, "internal static void TickSharedRope("), StringComparison.Ordinal);
        Assert.Contains("ReturnBelayToClimbot()", MethodBody(ReadGameSource("Roping", "RopeInterop.Fall.cs"),
            "internal static void FinishLeavingUntie()"), StringComparison.Ordinal);
        Assert.Contains("ClimbotReturnPolicy.Decide(", MethodBody(shared, "internal static void ReturnBelayToClimbot()"), StringComparison.Ordinal);
        Assert.Contains(".AttachToPiton(", MethodBody(shared, "private static int ClipPlacedPitons("), StringComparison.Ordinal);
        // A swing the untie cut short comes down through Cairn's own call.
        Assert.Contains("EndLeftoverSwing(", MethodBody(shared, "internal static void ReturnBelayToClimbot()"), StringComparison.Ordinal);
        Assert.Contains(".SwingUnspawnCurrentPivotAndExtremity()",
            MethodBody(shared, "private static void EndLeftoverSwing("), StringComparison.Ordinal);
        Assert.Contains("UnparkClimbot()", MethodBody(shared, "internal static void DetachAllSegments()"), StringComparison.Ordinal);

        // Elsewhere, that climber's ghost Climbot keeps its rope object but does not draw it.
        Assert.Contains("ShouldDisplayRope", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ForceHidden", source, StringComparison.Ordinal);
        Assert.DoesNotContain("NetplayRemoteClimbot.Update", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Object.Destroy", source, StringComparison.Ordinal);
        Assert.Contains("SetVisible(false, false)", source, StringComparison.Ordinal);
        Assert.Contains("SaveStillLoading()", source, StringComparison.Ordinal);
        Assert.Contains("LoadingState.LoadingSave", source, StringComparison.Ordinal);
        Assert.Contains("BivouacSyncGate.AtCamp", MethodBody(source, "private static void AfterRopeLine("), StringComparison.Ordinal);
        Assert.Contains("RopeLinkState.IsTied(rp.Id)", ghosts, StringComparison.Ordinal);
        Assert.Contains("ClimbotRopePatch.HideRemote", ghosts, StringComparison.Ordinal);
        Assert.Contains("ClimbotRopePatch.ShowRemote", ghosts, StringComparison.Ordinal);

        // The Rope Team rules stay armed through camp and drop when the session ends.
        Assert.Contains("RulesArmed", bootstrap, StringComparison.Ordinal);
        Assert.DoesNotContain("Disarm", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("HandBackToCairn", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("RestForBivouac", bivouac, StringComparison.Ordinal);
        Assert.Contains("ClimbotRopePatch.Install", registry, StringComparison.Ordinal);
        Assert.Contains("ClimbotRopePatch.Uninstall", registry, StringComparison.Ordinal);
    }

    [Fact]
    public void ClimbotInstantHandoverStaysUnpatched()
    {
        // Il2CppInterop's detour reads the Nullable<int> argument as a pointer, and the
        // waterfall cutscene's call then crashes the game.
        var source = ReadGameSource("Roping", "ClimbotPitonRecoveryPatch.cs");

        Assert.DoesNotContain("nameof(RobotPawnController.TransferPitonsInstantWithNoAnimation)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(RobotPawnController.TransferPitonsIfCloseEnough)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TeleportStandsTheClimberWithCairnsOwnMove()
    {
        // Cairn's capsule move on its own returns without moving a walking climber, so /tp and
        // /bring reported a teleport that never happened.
        var teleport = ReadGameSource("World", "TeleportInterop.cs");

        Assert.Contains("LocalPlacementInterop.TryMove(", MethodBody(teleport, "private static bool PlaceWalkingBody("), StringComparison.Ordinal);
        Assert.DoesNotContain("TryTeleportAndMoveCapsuleFromSecurePosition", teleport, StringComparison.Ordinal);
        Assert.DoesNotContain("transform.position =", teleport, StringComparison.Ordinal);
    }

    [Fact]
    public void EachFunctionAModContextTurnsOffIsDecidedWhereItIsRead()
    {
        var roping = Path.Combine(ProjectDirectory, "Internal", "Game", "Roping");
        var couple = File.ReadAllText(Path.Combine(roping, "RopeCoupleController.cs"));
        var pitons = File.ReadAllText(Path.Combine(roping, "RopeInterop.Pitons.cs"));
        var feature = File.ReadAllText(Path.Combine(ProjectDirectory, "Framework", "MultiplayerFeature.cs"));
        var revive = File.ReadAllText(Path.Combine(ProjectDirectory, "Features", "ReviveFeature.cs"));

        // Only tying in is the mod's to stop: a tied climber must always be able to untie or cut.
        Assert.Contains("private static bool ModsAllowTying => CairnMultiplayer.Api.MultiplayerApi.Runtime.Context.RopeLinking;",
            couple, StringComparison.Ordinal);
        var input = MethodBody(couple, "private void HandleRopeClipInput()");
        var untie = input.IndexOf("ReleaseClip(self, neighbour);", StringComparison.Ordinal);
        Assert.True(untie >= 0 && untie < input.IndexOf("if (!ModsAllowTying) return;", StringComparison.Ordinal));
        Assert.Contains("!linked && ModsAllowTying && HasClipTargetInRange()",
            MethodBody(couple, "private void TickRopePrompt()"), StringComparison.Ordinal);
        Assert.DoesNotContain("ModsAllowTying", MethodBody(couple, "internal void Tick()"), StringComparison.Ordinal);
        Assert.Contains("Runtime.Context.PitonSync",
            MethodBody(pitons, "internal static void SyncPitons("), StringComparison.Ordinal);
        Assert.Contains("ModsAllowHeldDeaths => Session.Context.HeldDeaths", feature, StringComparison.Ordinal);
        Assert.Contains("if (!ModsAllowHeldDeaths) return false;",
            MethodBody(revive, "private bool SomebodyCanStillHelp()"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheChatAndTheHudShowPlayersTextAsTyped()
    {
        // Player names, chat lines and mods' text reach these labels: a tag in them must not
        // resize or recolour the screen.
        foreach (var file in new[] { "GameApiAdapters.cs", "ChatController.cs" })
        {
            var source = File.ReadAllText(Path.Combine(ProjectDirectory, "Internal", "Game", file));
            Assert.Equal(Regex.Matches(source, @"new GUIStyle\(GUI\.skin").Count,
                Regex.Matches(source, @"richText = false").Count);
        }
    }

    [Fact]
    public void RopeTeamDefersSavesToCairn()
    {
        var roping = Path.Combine(ProjectDirectory, "Internal", "Game", "Roping");
        var bivouacDir = Path.Combine(ProjectDirectory, "Internal", "Game", "Bivouac");
        var registry = File.ReadAllText(Path.Combine(
            ProjectDirectory, "Internal", "Game", "GamePatchRegistry.cs"));
        var bootstrap = File.ReadAllText(Path.Combine(ProjectDirectory, "Bootstrap", "Mod.cs"));
        var runtime = File.ReadAllText(Path.Combine(ProjectDirectory, "Bootstrap", "Mod.Runtime.cs"));
        var bivouac = File.ReadAllText(Path.Combine(bivouacDir, "BivouacSyncGate.cs"));
        var entry = File.ReadAllText(Path.Combine(bivouacDir, "BivouacEntryGatePatch.cs"));
        var guard = File.ReadAllText(Path.Combine(roping, "SavegamePitonGuardPatch.cs"));

        Assert.False(File.Exists(Path.Combine(roping, "BivouacSaveGatePatch.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "BivouacSaveSlotNotice.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "BivouacSavePolicy.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "BivouacSaveSession.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "RopeInterop.Rest.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "CampSaveFilePatch.cs")));
        Assert.False(File.Exists(Path.Combine(roping, "SavegameLoadPatch.cs")));
        Assert.DoesNotContain("BivouacSaveGatePatch", registry, StringComparison.Ordinal);
        Assert.Contains("SavegamePitonGuardPatch.Install", registry, StringComparison.Ordinal);
        Assert.Contains("SavegamePitonGuardPatch.Uninstall", registry, StringComparison.Ordinal);
        Assert.Contains("BivouacEntryGatePatch.Install", registry, StringComparison.Ordinal);
        Assert.Contains("BivouacEntryGatePatch.Uninstall", registry, StringComparison.Ordinal);
        Assert.DoesNotContain("BivouacSaveSlotNotice", runtime, StringComparison.Ordinal);
        Assert.DoesNotContain("HandBackToCairn", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("RestForBivouac", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("RestForSave", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("WriteToSavegame", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("ref Savegame", bivouac, StringComparison.Ordinal);
        Assert.DoesNotContain("WriteToSavegame", entry, StringComparison.Ordinal);
        Assert.DoesNotContain("ref Savegame", entry, StringComparison.Ordinal);
        Assert.Contains("WriteToSavegame", guard, StringComparison.Ordinal);
        Assert.DoesNotContain("ref Savegame", guard, StringComparison.Ordinal);
        Assert.Contains("Wait for your partner.", entry, StringComparison.Ordinal);
        Assert.Contains("Func<bool> ropeTeamSession", entry, StringComparison.Ordinal);
        Assert.Contains("StoryLaunchSetupPatch.MultiplayerStoryPending", bootstrap, StringComparison.Ordinal);
        Assert.Contains("Lobby.IsInLobby", bootstrap, StringComparison.Ordinal);
        Assert.Contains("IsHandshakeComplete", bootstrap, StringComparison.Ordinal);
        Assert.Contains("BivouacEntryGatePatch.Bind", bootstrap, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRestWaitsOnWhereAPartnerStandsNotOnTheirAnimationRoot()
    {
        var reach = MethodBody(ReadGameSource("Bivouac", "BivouacEntryGatePatch.cs"),
            "private static bool PartnersAreHere(");

        Assert.Contains("TryGetLinkPosition(player.Id", reach, StringComparison.Ordinal);
        Assert.DoesNotContain("player.X", reach, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRestDoesNotTellCampsApartByTheLastZoneLoaded()
    {
        var reach = MethodBody(ReadGameSource("Bivouac", "BivouacEntryGatePatch.cs"),
            "private static bool PartnersAreHere(");

        Assert.DoesNotContain("SceneName", reach, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheHighestClimberPlaces()
    {
        var source = ReadGameSource("Roping", "TeamPitonPlacePatch.cs");
        var roles = ReadGameSource("Roping", "RopeTeamRoles.cs");

        // Cairn asks whether this client is the rope head before it arms a piton without
        // Climbot; outside a room that answer is always false, so the rope answers it.
        Assert.Contains("IsLocalClientRopeHead", source, StringComparison.Ordinal);
        Assert.Contains("nameof(AnswerRopeHead)", source, StringComparison.Ordinal);
        // The two ways in are refused below the head. Cairn's own check takes its reason
        // as an out enum and is not patched.
        Assert.Contains("nameof(CrossMenuAddPitonAction.IsAvailable)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(ClimbingGearItem.CanUse)", source, StringComparison.Ordinal);
        Assert.Contains("postfix:", source, StringComparison.Ordinal);
        Assert.Contains("AllowsPlacement", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CanAddPiton", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PitonUnusabilityReason", source, StringComparison.Ordinal);
        Assert.Contains("RopeChainRules.MayPlace(LocalRole)", roles, StringComparison.Ordinal);
    }

    [Fact]
    public void ReverseEngineeredInteropUsesGeneratedApisInsteadOfManualIl2CppLayouts()
    {
        var localPlayer = ReadGameSource("Players", "LocalPlayerInterop.cs");
        var mainMenu = ReadGameSource("MainMenu", "MainMenuInterop.cs");
        var time = ReadGameSource("TimeInterop.cs");
        var lamp = ReadGameSource("Players", "LampInterop.cs");
        var setFrame = ReadGameSource("Players", "NetplaySetFramePatch.cs");
        var pitons = ReadGameSource("Roping", "RopeInterop.Pitons.cs");

        Assert.Contains("PawnManager.Instance?.MCGameObject", localPlayer, StringComparison.Ordinal);
        Assert.Contains("NativeMainMenu.ForceStepTransition", mainMenu, StringComparison.Ordinal);
        Assert.Contains("PlayerStateFeedbacks.Instance", time, StringComparison.Ordinal);
        Assert.Contains("lamp.SetMode(", lamp, StringComparison.Ordinal);
        Assert.Contains("instance.currentFrame = frame", setFrame, StringComparison.Ordinal);
        Assert.Contains("lifeline.AddPiton(", pitons, StringComparison.Ordinal);
        Assert.Contains("lifeline.RemovePiton(", pitons, StringComparison.Ordinal);
        Assert.Contains("PlacedPitons", pitons, StringComparison.Ordinal);

        var combined = string.Concat(localPlayer, mainMenu, time, lamp, setFrame, pitons);
        Assert.DoesNotContain("GetIl2CppField", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("il2cpp_field_get_offset", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("il2cpp_runtime_invoke", combined, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteWeatherOverrideUsesCairnsNativeCleanupLifecycle()
    {
        var weather = ReadGameSource("WeatherInterop.cs");

        Assert.Contains("forcedInifiniteStateDefOrigin", weather, StringComparison.Ordinal);
        Assert.Contains("ForceInfiniteWeatherState(\n                null", weather, StringComparison.Ordinal);
        Assert.Contains("DefineWeatherDefinitionsArray()", weather, StringComparison.Ordinal);
        Assert.Contains("TriggerCurrentWeatherState()", weather, StringComparison.Ordinal);
        Assert.Contains("WindOverride.NoOverride", weather, StringComparison.Ordinal);
    }

    private static IEnumerable<string> SourceFilesUnder(string relativeDirectory)
    {
        var directory = Path.Combine(ProjectDirectory, relativeDirectory);
        return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                           && !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar));
    }

    private static string ReadGameSource(params string[] relativePath)
        => File.ReadAllText(relativePath.Aggregate(
            Path.Combine(ProjectDirectory, "Internal", "Game"), Path.Combine));

    private static string MethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0) return source.Substring(start, i - start + 1);
            }
        }

        throw new InvalidOperationException(signature);
    }

    private static bool ContainsEngineUsing(string source)
    {
        return source.Contains("using Unity", StringComparison.Ordinal)
               || source.Contains("using Il2Cpp", StringComparison.Ordinal)
               || source.Contains("using HarmonyLib", StringComparison.Ordinal)
               || source.Contains("using MelonLoader", StringComparison.Ordinal)
               || source.Contains("using Steamworks", StringComparison.Ordinal);
    }
}
