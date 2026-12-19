#nullable enable

using System.IO;
using CairnMultiplayer.Shared;
using CairnMultiplayer.Shared.Extensions;
using Xunit;

namespace CairnMultiplayerShared.Tests;

public sealed class ExtensionNegotiatorTests
{
    [Fact]
    public void RequiredExtensionMissingOnClientRejectsConnection()
    {
        var result = ExtensionNegotiator.Negotiate(
            new[] { Entry("com.example.required", "1.2.0", required: true) },
            System.Array.Empty<ExtensionManifestEntry>());

        Assert.False(result.Accepted);
        Assert.Equal("This lobby needs the mod 'com.example.required' (1.2.0). Install it, then join again.",
            result.Reason);
    }

    [Fact]
    public void OptionalExtensionMissingOnClientIsSimplyDisabled()
    {
        var result = ExtensionNegotiator.Negotiate(
            new[] { Entry("com.example.optional", "1.0.0") },
            System.Array.Empty<ExtensionManifestEntry>());

        Assert.True(result.Accepted);
        Assert.Empty(result.EnabledExtensionIds);
    }

    [Fact]
    public void MutuallyCompatibleExtensionIsEnabled()
    {
        var host = Entry("com.example.shared", "1.4.0", minimum: "1.2.0", maximum: "1.9.0");
        var client = Entry("com.example.shared", "1.6.0", minimum: "1.0.0", maximum: "2.0.0");

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.True(result.Accepted);
        Assert.Equal(new[] { "com.example.shared" }, result.EnabledExtensionIds);
    }

    [Fact]
    public void OptionalIncompatibleExtensionIsDisabled()
    {
        var host = Entry("com.example.shared", "2.0.0", maximum: "1.9.0");
        var client = Entry("com.example.shared", "1.5.0", maximum: "1.9.0");

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.True(result.Accepted);
        Assert.Empty(result.EnabledExtensionIds);
    }

    [Fact]
    public void ClientRequiredExtensionMissingOnHostRejectsConnection()
    {
        var result = ExtensionNegotiator.Negotiate(
            System.Array.Empty<ExtensionManifestEntry>(),
            new[] { Entry("com.example.client", "1.0.0", required: true) });

        Assert.False(result.Accepted);
        Assert.Equal("The host does not have the mod 'com.example.client', which your game requires.",
            result.Reason);
    }

    [Fact]
    public void RequiredIncompatibleExtensionNamesBothVersions()
    {
        var host = Entry("com.example.shared", "2.0.0", required: true, minimum: "2.0");
        var client = Entry("com.example.shared", "1.5.0");

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.False(result.Accepted);
        Assert.Equal("The mod 'com.example.shared' does not match: the host has 2.0.0, you have 1.5.0.",
            result.Reason);
    }

    [Theory]
    [InlineData("1.9.0", true)]
    [InlineData("1.9.5", true)]
    [InlineData("1.9", true)]
    [InlineData("1.9.5.3", true)]
    [InlineData("1.10.0", false)]
    [InlineData("2.0", false)]
    public void AMaximumBoundAcceptsEveryVersionItDoesNotSpellOut(string clientVersion, bool enabled)
    {
        var host = Entry("com.example.shared", "1.9.0", maximum: "1.9");
        var client = Entry("com.example.shared", clientVersion);

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.True(result.Accepted);
        Assert.Equal(enabled, result.EnabledExtensionIds.Count == 1);
    }

    [Theory]
    [InlineData("1.2", true)]
    [InlineData("1.2.0", true)]
    [InlineData("1.2.0.0", true)]
    [InlineData("1.1.9", false)]
    public void AMinimumBoundReadsMissingComponentsAsZero(string clientVersion, bool enabled)
    {
        var host = Entry("com.example.shared", "1.4.0", minimum: "1.2");
        var client = Entry("com.example.shared", clientVersion);

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.True(result.Accepted);
        Assert.Equal(enabled, result.EnabledExtensionIds.Count == 1);
    }

    [Fact]
    public void AShortPeerVersionMeetsAFullBound()
    {
        var host = Entry("com.example.shared", "1.9", minimum: "1.0.0", maximum: "1.9.0");
        var client = Entry("com.example.shared", "1.9.0", minimum: "1.9.0", maximum: "1.9.0");

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.Equal(new[] { "com.example.shared" }, result.EnabledExtensionIds);
    }

    [Fact]
    public void DuplicateExtensionIdRejectsConnection()
    {
        var duplicate = Entry("com.example.duplicate", "1.0.0");
        var result = ExtensionNegotiator.Negotiate(
            new[] { duplicate, duplicate },
            System.Array.Empty<ExtensionManifestEntry>());

        Assert.False(result.Accepted);
        Assert.Contains("more than once", result.Reason);
    }

    [Fact]
    public void ExtensionPacketsRoundTripOpaquePayloads()
    {
        var packet = new ClientExtensionCommand
        {
            RequestId = 42,
            ExtensionId = "com.example.roundtrip",
            CommandId = "open-door",
            Payload = new byte[] { 1, 2, 3, 4 },
        };

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            packet.Serialize(writer);
        stream.Position = 0;
        var decoded = new ClientExtensionCommand();
        using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            decoded.Deserialize(reader);

        Assert.Equal(packet.RequestId, decoded.RequestId);
        Assert.Equal(packet.ExtensionId, decoded.ExtensionId);
        Assert.Equal(packet.CommandId, decoded.CommandId);
        Assert.Equal(packet.Payload, decoded.Payload);
    }

    [Fact]
    public void RefusalNamesTheModByItsDisplayName()
    {
        var result = ExtensionNegotiator.Negotiate(
            new[] { Entry("com.example.gym", "1.2.0", required: true, displayName: "Custom Gym") },
            System.Array.Empty<ExtensionManifestEntry>());

        Assert.Equal("This lobby needs the mod 'Custom Gym' (com.example.gym 1.2.0). Install it, then join again.",
            result.Reason);
    }

    [Fact]
    public void MismatchNamesTheModByItsDisplayName()
    {
        var host = Entry("com.example.gym", "2.0.0", required: true, minimum: "2.0", displayName: "Custom Gym");
        var client = Entry("com.example.gym", "1.0.0", displayName: "Custom Gym");

        var result = ExtensionNegotiator.Negotiate(new[] { host }, new[] { client });

        Assert.Equal("The mod 'Custom Gym' (com.example.gym) does not match: the host has 2.0.0, you have 1.0.0.",
            result.Reason);
    }

    [Theory]
    [InlineData("Custom Gym", "Custom Gym")]
    [InlineData("  <color=red>Gym</color>\n", "color=redGym/color")]
    [InlineData("\u0007\t", "")]
    [InlineData("\u202Eevil\u200B", "evil")]
    [InlineData(null, "")]
    public void DisplayNameIsSanitizedBeforeItIsShown(string? advertised, string shown)
        => Assert.Equal(shown, ExtensionNegotiator.SanitizeDisplayName(advertised));

    [Fact]
    public void DisplayNameIsCutToTheLimit()
        => Assert.Equal(Protocol.MaxExtensionDisplayNameLength,
            ExtensionNegotiator.SanitizeDisplayName(new string('x', 500)).Length);

    [Fact]
    public void DisplayNameIsNeverCutInsideACharacter()
    {
        string advertised = new string('x', Protocol.MaxExtensionDisplayNameLength - 1) + "\uD83E\uDDD7";

        Assert.Equal(new string('x', Protocol.MaxExtensionDisplayNameLength - 1),
            ExtensionNegotiator.SanitizeDisplayName(advertised));
    }

    [Fact]
    public void AHalfCharacterIsDropped()
        => Assert.Equal("Gym", ExtensionNegotiator.SanitizeDisplayName("Gym " + (char)0xD83D));

    private static ExtensionManifestEntry Entry(
        string id,
        string version,
        bool required = false,
        string minimum = "",
        string maximum = "",
        string displayName = "")
        => new()
        {
            Id = id,
            Version = version,
            MinimumPeerVersion = minimum,
            MaximumPeerVersion = maximum,
            Required = required,
            DisplayName = displayName,
        };
}
