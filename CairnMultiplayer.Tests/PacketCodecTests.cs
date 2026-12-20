#nullable enable

using System.IO;
using System.Text;
using CairnMultiplayer.Shared;
using Xunit;

namespace CairnMultiplayerShared.Tests;

public class PacketCodecTests
{
    [Theory]
    [InlineData("hello")]
    [InlineData("")]
    [InlineData("héllo wörld 🌍")]
    [InlineData("a string with\nnewlines\tand tabs")]
    public void WriteString_ReadString_RoundTrip(string value)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            PacketCodec.WriteString(w, value);
        }
        ms.Position = 0;
        using var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: false);
        var got = PacketCodec.ReadString(r);
        Assert.Equal(value, got);
    }

    [Fact]
    public void WriteString_NullIsTreatedAsEmpty()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            PacketCodec.WriteString(w, null);
        }
        ms.Position = 0;
        using var r = new BinaryReader(ms);
        Assert.Equal("", PacketCodec.ReadString(r));
    }

    [Fact]
    public void WriteString_UsesLittleEndianUInt16Prefix()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            PacketCodec.WriteString(w, "ab");
        }
        var bytes = ms.ToArray();
        Assert.Equal(4, bytes.Length);
        Assert.Equal(0x02, bytes[0]);
        Assert.Equal(0x00, bytes[1]);
        Assert.Equal((byte)'a', bytes[2]);
        Assert.Equal((byte)'b', bytes[3]);
    }

    [Fact]
    public void WriteString_RejectsOversizedPayload()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        Assert.Throws<InvalidDataException>(() => PacketCodec.WriteString(w, new string('x', ushort.MaxValue + 1)));
    }

    [Fact]
    public void Frame_RejectsOversizedPayload()
    {
        var packet = new ClientHandshake { PlayerName = new string('x', ushort.MaxValue) };
        Assert.Throws<InvalidDataException>(() => PacketCodec.Frame(PacketId.ClientHandshake, packet));
    }

    [Fact]
    public void PitonSnapshotPreservesThePlacersIdSeparatelyFromTheHostId()
    {
        var sent = new ServerPitonPlaced { FromPlayerId = 2, PitonId = 41, SourcePitonId = 7,
            PosX = 3, RotW = 1, Quality = 1, PitonHp = 80, ItemId = 5, RopeOwnerId = 9 };
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true)) sent.Serialize(writer);
        Assert.Equal(53, buffer.Length); // Protocol 19 adds the rope owner at the end.
        buffer.Position = 0;
        using var reader = new BinaryReader(buffer);
        var received = new ServerPitonPlaced(); received.Deserialize(reader);
        Assert.Equal(sent.FromPlayerId, received.FromPlayerId);
        Assert.Equal(sent.PitonId, received.PitonId); Assert.Equal(sent.SourcePitonId, received.SourcePitonId);
        Assert.Equal(sent.PosX, received.PosX); Assert.Equal(sent.PitonHp, received.PitonHp);
        Assert.Equal(sent.RopeOwnerId, received.RopeOwnerId);
        Assert.Equal(buffer.Length, buffer.Position);
    }
}

public class ProtocolVersionTests
{
    // Safeguard: if someone bumps the version by mistake without changing the format,
    // this test is a reminder that the change must also be documented in the mod and the launcher.
    [Fact]
    public void Version_IsKnownConstant()
    {
        // When you bump Protocol.Version, update this value AND the release notes
        // to signal to clients that they need to update.
        Assert.Equal(20, Protocol.Version);
    }

    [Fact]
    public void DefaultPort_InEphemeralRange()
    {
        Assert.InRange(Protocol.DefaultPort, 1024, 65535);
    }

    [Theory]
    [InlineData(GameDifficulty.Alpinist, 1769420573)]
    [InlineData(GameDifficulty.Explorer, 766328718)]
    [InlineData(GameDifficulty.FreeSolo, -1944667143)]
    [InlineData(GameDifficulty.FreeRoam, 418187680)]
    public void GameDifficulty_ValuesAreStable(GameDifficulty d, int expected)
    {
        // These values come from the Cairn game — if they change, existing packets
        // become unreadable. Safeguard against an accidental refactor.
        Assert.Equal(expected, (int)d);
    }
}

public class FeatureStreamPacketTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClientFeatureStream_CarriesTheReliabilityFlag(bool reliable)
    {
        var sent = new ClientFeatureStream
        {
            Channel = 4242,
            Reliable = reliable,
            Payload = new byte[] { 1, 2, 3 },
        };

        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            sent.Serialize(w);
        }
        ms.Position = 0;
        using var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: false);

        var received = new ClientFeatureStream();
        received.Deserialize(r);

        Assert.Equal(sent.Channel, received.Channel);
        Assert.Equal(reliable, received.Reliable);
        Assert.Equal(sent.Payload, received.Payload);
    }
}

public class HandPosePacketTests
{
    [Fact]
    public void HandPosePackedSize_MatchesFingerBoneCount()
    {
        Assert.Equal(38, Protocol.FingerBoneCount);
        Assert.Equal(Protocol.FingerBoneCount * QuaternionCodec.PackedSize, Protocol.HandPosePackedSize);
        Assert.Equal(152, Protocol.HandPosePackedSize);
    }
}

public class WeatherSyncDataTests
{
    [Fact]
    public void WeatherSyncData_RoundTrips()
    {
        var state = new WeatherSyncData
        {
            IsValid = true,
            WeatherType = 3,
            RainType = 2,
            ThunderType = 1,
            FogType = 1,
            CloudsType = 2,
            WindType = 2,
            WindOverride = 3,
            SnowRainForceMode = 1,
            RemainingDuration = 42.5f,
            UseSnowInsteadOfRain01 = 0.75f,
            WindForce = 12.25f,
            WindForce01 = 0.5f,
            WindDirX = 1f,
            WindDirY = 0f,
            WindDirZ = -1f,
            WindAngle = 180f,
        };

        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            state.Serialize(w);

        ms.Position = 0;
        using var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: false);
        var got = new WeatherSyncData();
        got.Deserialize(r);

        Assert.True(got.IsValid);
        Assert.Equal(state.WeatherType, got.WeatherType);
        Assert.Equal(state.RainType, got.RainType);
        Assert.Equal(state.ThunderType, got.ThunderType);
        Assert.Equal(state.FogType, got.FogType);
        Assert.Equal(state.CloudsType, got.CloudsType);
        Assert.Equal(state.WindType, got.WindType);
        Assert.Equal(state.WindOverride, got.WindOverride);
        Assert.Equal(state.SnowRainForceMode, got.SnowRainForceMode);
        Assert.Equal(state.RemainingDuration, got.RemainingDuration);
        Assert.Equal(state.UseSnowInsteadOfRain01, got.UseSnowInsteadOfRain01);
        Assert.Equal(state.WindForce, got.WindForce);
        Assert.Equal(state.WindForce01, got.WindForce01);
        Assert.Equal(state.WindDirX, got.WindDirX);
        Assert.Equal(state.WindDirY, got.WindDirY);
        Assert.Equal(state.WindDirZ, got.WindDirZ);
        Assert.Equal(state.WindAngle, got.WindAngle);
    }
}

public class NetFrameDataTests
{
    [Fact]
    public void NetFrameData_RoundTrips()
    {
        var frame = new NetFrameData
        {
            IsValid = true,
            Flags = 7,
            Positions = new[] { 1f, 2f, 3f, 4f, 5f, 6f },
            Eulers = new[] { 10f, 20f, 30f },
        };

        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            frame.Serialize(w);

        ms.Position = 0;
        using var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: false);
        var got = new NetFrameData();
        got.Deserialize(r);

        Assert.True(got.IsValid);
        Assert.Equal(7, got.Flags);
        Assert.Equal(frame.Positions, got.Positions);
        Assert.Equal(frame.Eulers, got.Eulers);
    }

    [Fact]
    public void NetFrameData_RejectsMalformedVectorArray()
    {
        var frame = new NetFrameData
        {
            IsValid = true,
            Flags = 1,
            Positions = new[] { 1f, 2f },
            Eulers = new[] { 0f, 0f, 0f },
        };

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        Assert.Throws<InvalidDataException>(() => frame.Serialize(w));
    }
}

public class ExtensionPacketCodecTests
{
    [Fact]
    public void ManifestEntryCarriesTheDisplayName()
    {
        var received = RoundTrip(new ClientExtensionManifest
        {
            Entries = new[]
            {
                new ExtensionManifestEntry { Id = "com.example.gym", Version = "1.0.0", DisplayName = "Custom Gym" },
            },
        });

        Assert.Equal("Custom Gym", Assert.Single(received.Entries).DisplayName);
    }

    [Fact]
    public void StateChunkRoundTrips()
    {
        var sent = new ServerExtensionStateChunk
        {
            ExtensionId = "com.example.gym",
            StateId = "layout",
            ScopePlayerId = 7,
            Revision = 42,
            TotalLength = 100_000,
            Offset = 16_384,
            Data = new byte[] { 1, 2, 3 },
        };

        var received = RoundTrip(sent);

        Assert.Equal(sent.ExtensionId, received.ExtensionId);
        Assert.Equal(sent.StateId, received.StateId);
        Assert.Equal(sent.ScopePlayerId, received.ScopePlayerId);
        Assert.Equal(sent.Revision, received.Revision);
        Assert.Equal(sent.TotalLength, received.TotalLength);
        Assert.Equal(sent.Offset, received.Offset);
        Assert.Equal(sent.Data, received.Data);
    }

    [Fact]
    public void StateChunkRefusesMoreThanOneChunkOfData()
    {
        var oversized = new ServerExtensionStateChunk { Data = new byte[Protocol.ExtensionStateChunkBytes + 1] };

        Assert.Throws<InvalidDataException>(() => RoundTrip(oversized));
    }

    [Fact]
    public void StreamPacketsRoundTrip()
    {
        var fromClient = RoundTrip(new ClientExtensionStream
        {
            ExtensionId = "com.example.gym",
            StreamId = "ghost",
            Payload = new byte[] { 4, 5 },
        });
        var fromHost = RoundTrip(new ServerExtensionStream
        {
            FromPlayerId = 3,
            ExtensionId = "com.example.gym",
            StreamId = "ghost",
            Payload = new byte[] { 6 },
        });

        Assert.Equal("ghost", fromClient.StreamId);
        Assert.Equal(new byte[] { 4, 5 }, fromClient.Payload);
        Assert.Equal(3, fromHost.FromPlayerId);
        Assert.Equal(new byte[] { 6 }, fromHost.Payload);
    }

    [Fact]
    public void StreamPacketsRefuseOversizedPayloads()
    {
        var payload = new byte[Protocol.MaxExtensionStreamPayloadBytes + 1];

        Assert.Throws<InvalidDataException>(() => RoundTrip(new ClientExtensionStream { Payload = payload }));
        Assert.Throws<InvalidDataException>(() => RoundTrip(new ServerExtensionStream { Payload = payload }));
    }

    [Fact]
    public void StreamPacketWithLongestIdsStaysUnderTheUnreliableLimit()
    {
        var packet = new ServerExtensionStream
        {
            FromPlayerId = int.MaxValue,
            ExtensionId = new string('a', 64),
            StreamId = new string('b', 64),
            Payload = new byte[Protocol.MaxExtensionStreamPayloadBytes],
        };

        // The Steam transport sends anything above 1100 bytes reliably; the frame adds a
        // 2-byte length that the Steam payload does not carry.
        Assert.True(PacketCodec.Frame(PacketId.ServerExtensionStream, packet).Length - 2 <= 1100);
    }

    private static T RoundTrip<T>(T packet) where T : IPacket, new()
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            packet.Serialize(w);
        }
        ms.Position = 0;
        using var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: false);
        var received = new T();
        received.Deserialize(r);
        return received;
    }
}
