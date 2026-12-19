using System;
using System.Diagnostics;
using CairnMultiplayerMod.Internal.Extensions;

namespace CairnMultiplayer.Api;

/// <summary>
/// Real-time data any player may send many times a second, such as a position. The host relays
/// it to every other player with the extension. Nothing is guaranteed: a payload can be lost or
/// arrive out of order, and a player joining later never sees earlier ones.
/// </summary>
public sealed class MultiplayerStream<T> : IMultiplayerStreamHandle
{
    private const double FailureReportIntervalSeconds = 5;

    private readonly ExtensionRuntime _runtime;
    private readonly Action<string> _reportFailure;
    private long _lastFailureReport;
    private int _unreportedFailures;

    internal MultiplayerStream(ExtensionRuntime runtime, string extensionId, string streamId, PayloadCodec<T> codec,
        Action<string> reportFailure)
    {
        _runtime = runtime;
        ExtensionId = extensionId;
        StreamId = streamId;
        Codec = codec;
        _reportFailure = reportFailure;
    }

    internal string ExtensionId { get; }
    internal string StreamId { get; }
    internal PayloadCodec<T> Codec { get; }

    /// <summary>Raised on the game thread for each payload another player sent. Never for your own.</summary>
    public event Action<MultiplayerEventMessage<T>> Received;

    /// <summary>
    /// Sends the value to the other players. Returns false, without throwing, outside a ready
    /// session, when the extension is off for this player, or when the serialized value is
    /// larger than 900 bytes.
    /// </summary>
    public bool Send(T value) => _runtime.SendStream(this, value);

    bool IMultiplayerStreamHandle.Deliver(int sourcePlayerId, byte[] payload)
    {
        T value;
        try { value = Codec.Deserialize(payload); }
        catch (Exception ex)
        {
            ReportFailure($"Dropped a malformed payload from player {sourcePlayerId}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }

        if (Received == null) return true;
        var message = new MultiplayerEventMessage<T>(sourcePlayerId, value);
        foreach (Action<MultiplayerEventMessage<T>> subscriber in Received.GetInvocationList())
        {
            try { subscriber(message); }
            catch (Exception ex) { ReportFailure($"Stream subscriber failed: {ex}"); }
        }
        return true;
    }

    /// <summary>A stream fails many times a second when it fails at all: log it every few seconds.</summary>
    internal void ReportFailure(string message)
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastFailureReport != 0 && now - _lastFailureReport < FailureReportIntervalSeconds * Stopwatch.Frequency)
        {
            _unreportedFailures++;
            return;
        }

        string unreported = _unreportedFailures > 0 ? $" ({_unreportedFailures} more failure(s) since the last report)" : "";
        _lastFailureReport = now;
        _unreportedFailures = 0;
        _reportFailure?.Invoke($"Stream '{StreamId}': {message}{unreported}");
    }
}
