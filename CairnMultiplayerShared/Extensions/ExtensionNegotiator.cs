using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CairnMultiplayer.Shared.Extensions;

public sealed class ExtensionNegotiationResult
{
    private ExtensionNegotiationResult(bool accepted, string reason, IReadOnlyList<string> enabledExtensionIds)
    {
        Accepted = accepted;
        Reason = reason ?? "";
        EnabledExtensionIds = enabledExtensionIds ?? Array.Empty<string>();
    }

    public bool Accepted { get; }
    public string Reason { get; }
    public IReadOnlyList<string> EnabledExtensionIds { get; }

    public static ExtensionNegotiationResult Accept(IEnumerable<string> enabledIds)
        => new(true, "", enabledIds.OrderBy(id => id, StringComparer.Ordinal).ToArray());

    public static ExtensionNegotiationResult Reject(string reason)
        => new(false, reason, Array.Empty<string>());
}

/// <summary>
/// Pure, transport-independent compatibility negotiation for the managed multiplayer API.
/// Required extensions reject a peer when absent or incompatible. Optional extensions are
/// enabled only when both sides advertise mutually compatible versions.
/// </summary>
public static class ExtensionNegotiator
{
    public static ExtensionNegotiationResult Negotiate(
        IReadOnlyList<ExtensionManifestEntry> hostEntries,
        IReadOnlyList<ExtensionManifestEntry> clientEntries)
    {
        if (!TryIndex(hostEntries, "host", out var host, out var error))
            return ExtensionNegotiationResult.Reject(error);
        if (!TryIndex(clientEntries, "client", out var client, out error))
            return ExtensionNegotiationResult.Reject(error);

        var enabled = new List<string>();
        foreach (var pair in host)
        {
            var hostEntry = pair.Value;
            if (!client.TryGetValue(pair.Key, out var clientEntry))
            {
                if (hostEntry.Required)
                    return ExtensionNegotiationResult.Reject(
                        $"This lobby needs the mod {DescribeWithVersion(hostEntry)}. Install it, then join again.");
                continue;
            }

            if (!AreMutuallyCompatible(hostEntry, clientEntry, out var incompatibility))
            {
                if (hostEntry.Required || clientEntry.Required)
                    return ExtensionNegotiationResult.Reject(incompatibility);
                continue;
            }

            enabled.Add(pair.Key);
        }

        foreach (var pair in client)
        {
            if (pair.Value.Required && !host.ContainsKey(pair.Key))
            {
                return ExtensionNegotiationResult.Reject(
                    $"The host does not have the mod {Describe(pair.Value)}, which your game requires.");
            }
        }

        return ExtensionNegotiationResult.Accept(enabled);
    }

    public static bool IsValidExtensionId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length < 3 || id.Length > 64)
            return false;
        if (!IsLowerAlphaNumeric(id[0]))
            return false;

        for (int i = 1; i < id.Length; i++)
        {
            char c = id[i];
            if (!IsLowerAlphaNumeric(c) && c != '.' && c != '-' && c != '_')
                return false;
        }

        return true;
    }

    private static bool TryIndex(
        IReadOnlyList<ExtensionManifestEntry> entries,
        string owner,
        out Dictionary<string, ExtensionManifestEntry> index,
        out string error)
    {
        index = new Dictionary<string, ExtensionManifestEntry>(StringComparer.Ordinal);
        error = "";
        entries ??= Array.Empty<ExtensionManifestEntry>();
        if (entries.Count > ClientExtensionManifest.MaxEntries)
        {
            error = $"The {owner} advertised too many extensions ({entries.Count}).";
            return false;
        }

        foreach (var entry in entries)
        {
            if (!IsValidExtensionId(entry.Id))
            {
                error = $"The {owner} advertised an invalid extension id '{entry.Id}'.";
                return false;
            }
            if (!Version.TryParse(entry.Version, out _))
            {
                error = $"Extension '{entry.Id}' advertised an invalid version '{entry.Version}'.";
                return false;
            }
            if (!TryParseBound(entry.MinimumPeerVersion, out _) ||
                !TryParseBound(entry.MaximumPeerVersion, out _))
            {
                error = $"Extension '{entry.Id}' advertised an invalid compatibility range.";
                return false;
            }
            if (!index.TryAdd(entry.Id, entry))
            {
                error = $"The {owner} advertised extension '{entry.Id}' more than once.";
                return false;
            }
        }

        return true;
    }

    private static bool AreMutuallyCompatible(
        ExtensionManifestEntry host,
        ExtensionManifestEntry client,
        out string reason)
    {
        var hostVersion = Version.Parse(host.Version);
        var clientVersion = Version.Parse(client.Version);

        if (!Accepts(host, clientVersion) || !Accepts(client, hostVersion))
        {
            reason = $"The mod {Describe(host)} does not match: the host has {host.Version}, you have {client.Version}.";
            return false;
        }

        reason = "";
        return true;
    }

    private static bool Accepts(ExtensionManifestEntry consumer, Version peerVersion)
    {
        TryParseBound(consumer.MinimumPeerVersion, out var minimum);
        TryParseBound(consumer.MaximumPeerVersion, out var maximum);
        return (minimum == null || CompareToBound(peerVersion, minimum) >= 0) &&
               (maximum == null || CompareToBound(peerVersion, maximum) <= 0);
    }

    /// <summary>
    /// Compares only the components the bound spells out, reading a missing component of the
    /// peer as 0. A maximum of "1.9" thus accepts every 1.9.x, and a minimum of "1.2" is 1.2.0.
    /// System.Version alone would rank 1.9.0 above 1.9 and reject it.
    /// </summary>
    private static int CompareToBound(Version peer, Version bound)
    {
        int[] peerParts = { peer.Major, peer.Minor, peer.Build, peer.Revision };
        int[] boundParts = { bound.Major, bound.Minor, bound.Build, bound.Revision };
        for (int i = 0; i < boundParts.Length && boundParts[i] >= 0; i++)
        {
            int comparison = Math.Max(peerParts[i], 0).CompareTo(boundParts[i]);
            if (comparison != 0) return comparison;
        }
        return 0;
    }

    /// <summary>
    /// The display name a peer advertised, made safe to show: no control characters, no
    /// angle brackets the UI would read as rich text, and at most
    /// <see cref="Protocol.MaxExtensionDisplayNameLength"/> characters. Empty when none is left.
    /// </summary>
    public static string SanitizeDisplayName(string? displayName)
    {
        if (string.IsNullOrEmpty(displayName)) return "";
        var kept = new StringBuilder(Math.Min(displayName.Length, Protocol.MaxExtensionDisplayNameLength));
        for (int i = 0; i < displayName.Length; i++)
        {
            char c = displayName[i];
            if (char.IsControl(c) || c == '<' || c == '>'
                || char.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
            // A character outside the basic plane takes two chars: keep both halves or neither.
            int width = char.IsSurrogatePair(displayName, i) ? 2 : 1;
            if (width == 1 && char.IsSurrogate(c)) continue;
            if (kept.Length + width > Protocol.MaxExtensionDisplayNameLength) break;
            kept.Append(displayName, i, width);
            i += width - 1;
        }
        return kept.ToString().Trim();
    }

    // 'Custom Gym' (com.example.gym), or 'com.example.gym' when the mod has no display name.
    private static string Describe(ExtensionManifestEntry entry)
    {
        string name = SanitizeDisplayName(entry.DisplayName);
        return name.Length == 0 ? $"'{entry.Id}'" : $"'{name}' ({entry.Id})";
    }

    private static string DescribeWithVersion(ExtensionManifestEntry entry)
    {
        string name = SanitizeDisplayName(entry.DisplayName);
        return name.Length == 0 ? $"'{entry.Id}' ({entry.Version})" : $"'{name}' ({entry.Id} {entry.Version})";
    }

    private static bool TryParseBound(string value, out Version? version)
    {
        version = null;
        return string.IsNullOrWhiteSpace(value) || Version.TryParse(value, out version);
    }

    private static bool IsLowerAlphaNumeric(char c)
        => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
}
