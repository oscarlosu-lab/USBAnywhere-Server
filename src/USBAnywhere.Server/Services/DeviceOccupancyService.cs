// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Multi-User Occupancy, Nicknames & Release Requests
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Security.Cryptography;
using System.Text;

namespace USBAnywhere.Server.Services;

public sealed record DeviceOccupancyInfo(
    string BusId,
    string HolderName,
    string HolderIp,
    DateTime AttachedSinceUtc)
{
    public int DurationSeconds => Math.Max(0, (int)(DateTime.UtcNow - AttachedSinceUtc).TotalSeconds);
}

public sealed record ReleaseRequestEntry(
    string RequestId,
    string BusId,
    string DeviceName,
    string RequesterName,
    string RequesterIp,
    string HolderName,
    string HolderIp,
    DateTime RequestedAtUtc,
    string State);

/// <summary>
/// Tracks active multi-user occupants, friendly device nicknames, and pending
/// release requests with bounded TTL and strict input sanitization.
/// </summary>
public sealed class DeviceOccupancyService
{
    public const int RequestTtlSeconds = 120;
    public const int DuplicateWindowSeconds = 30;
    public const int MaxPendingRequests = 32;
    public const int ExplicitClaimGraceSeconds = 15;

    private readonly object _lock = new();
    private readonly Dictionary<string, DeviceOccupancyInfo> _occupants = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _explicitClaims = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ReleaseRequestEntry> _requests = new(StringComparer.OrdinalIgnoreCase);

    public static string SanitizeLabel(string? raw, int maxLength = 64)
    {
        if (string.IsNullOrWhiteSpace(raw) || maxLength <= 0)
            return string.Empty;

        var sb = new StringBuilder(Math.Min(raw.Length, maxLength));
        bool lastWasSpace = false;
        foreach (char ch in raw.Trim())
        {
            if (char.IsControl(ch) || ch == '\r' || ch == '\n')
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
                continue;
            }

            sb.Append(ch);
            lastWasSpace = false;
            if (sb.Length >= maxLength)
                break;
        }

        return sb.ToString().Trim();
    }

    public static string ExtractUsbSerialFromInstanceId(string? instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            return string.Empty;

        var parts = instanceId.Trim().Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return string.Empty;

        var candidate = parts[2].Trim();
        if (candidate.Length == 0 || candidate.Contains('&'))
            return string.Empty;

        return SanitizeLabel(candidate, 64);
    }

    public static string BuildNicknameKey(string? vidPid, string? serial, string busId)
    {
        var cleanVidPid = (vidPid ?? string.Empty).Trim().ToLowerInvariant();
        var cleanSerial = (serial ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(cleanVidPid) &&
            !string.IsNullOrWhiteSpace(cleanSerial) &&
            !cleanSerial.Contains('&'))
        {
            return $"{cleanVidPid}:{cleanSerial}";
        }

        return $"bus:{(busId ?? string.Empty).Trim().ToLowerInvariant()}";
    }

    public static string ResolveNickname(
        IReadOnlyDictionary<string, string>? map,
        string? vidPid,
        string? serial,
        string busId)
    {
        if (map == null || map.Count == 0)
            return string.Empty;

        var cleanVidPid = (vidPid ?? string.Empty).Trim().ToLowerInvariant();
        var cleanSerial = (serial ?? string.Empty).Trim().ToLowerInvariant();
        var cleanBus = (busId ?? string.Empty).Trim().ToLowerInvariant();

        string? FindKey(string key)
        {
            if (map.TryGetValue(key, out var direct))
                return direct;
            foreach (var kvp in map)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                    return kvp.Value;
            }
            return null;
        }

        if (!string.IsNullOrWhiteSpace(cleanVidPid) &&
            !string.IsNullOrWhiteSpace(cleanSerial) &&
            !cleanSerial.Contains('&'))
        {
            var bySerial = SanitizeLabel(FindKey($"{cleanVidPid}:{cleanSerial}"));
            if (!string.IsNullOrEmpty(bySerial))
                return bySerial;
        }

        if (!string.IsNullOrWhiteSpace(cleanBus))
        {
            var byBus = SanitizeLabel(FindKey($"bus:{cleanBus}"));
            if (!string.IsNullOrEmpty(byBus))
                return byBus;
        }

        if (!string.IsNullOrWhiteSpace(cleanVidPid))
        {
            var byVidPid = SanitizeLabel(FindKey(cleanVidPid));
            if (!string.IsNullOrEmpty(byVidPid))
                return byVidPid;
        }

        return string.Empty;
    }

    public DeviceOccupancyInfo Claim(string busId, string? holderName, string? holderIp)
    {
        var key = (busId ?? string.Empty).Trim();
        var cleanIp = SanitizeLabel(holderIp, 64);
        var cleanName = SanitizeLabel(holderName, 64);
        if (string.IsNullOrEmpty(cleanName))
            cleanName = !string.IsNullOrEmpty(cleanIp) ? cleanIp : "Remote client";

        lock (_lock)
        {
            if (_occupants.TryGetValue(key, out var existing) &&
                !string.IsNullOrEmpty(cleanIp) &&
                string.Equals(existing.HolderIp, cleanIp, StringComparison.OrdinalIgnoreCase))
            {
                var effectiveName = !string.IsNullOrWhiteSpace(holderName) ? cleanName : existing.HolderName;
                var updated = existing with { HolderName = effectiveName };
                _occupants[key] = updated;
                _explicitClaims.Add(key);
                return updated;
            }

            var info = new DeviceOccupancyInfo(key, cleanName, cleanIp, DateTime.UtcNow);
            _occupants[key] = info;
            _explicitClaims.Add(key);
            return info;
        }
    }

    public void Release(string busId)
    {
        var key = (busId ?? string.Empty).Trim();
        lock (_lock)
        {
            _occupants.Remove(key);
            _explicitClaims.Remove(key);
            foreach (var reqKey in _requests.Keys.ToList())
            {
                var entry = _requests[reqKey];
                if (string.Equals(entry.BusId, key, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(entry.State, "pending", StringComparison.OrdinalIgnoreCase))
                {
                    _requests[reqKey] = entry with { State = "expired" };
                }
            }
        }
    }

    public void SyncFromLiveDevices(IEnumerable<(string BusId, bool IsAttached, string? ClientIp)> liveDevices)
    {
        lock (_lock)
        {
            foreach (var (rawBus, isAttached, rawClientIp) in liveDevices)
            {
                var key = (rawBus ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(key))
                    continue;

                if (isAttached)
                {
                    _explicitClaims.Remove(key);
                    if (!_occupants.ContainsKey(key))
                    {
                        var cleanIp = SanitizeLabel(rawClientIp, 64);
                        var holder = !string.IsNullOrEmpty(cleanIp) ? cleanIp : "Remote client";
                        _occupants[key] = new DeviceOccupancyInfo(key, holder, cleanIp, DateTime.UtcNow);
                    }
                    else if (!string.IsNullOrWhiteSpace(rawClientIp) &&
                             string.IsNullOrEmpty(_occupants[key].HolderIp))
                    {
                        var cleanIp = SanitizeLabel(rawClientIp, 64);
                        _occupants[key] = _occupants[key] with { HolderIp = cleanIp };
                    }
                }
                else
                {
                    if (_explicitClaims.Contains(key) &&
                        _occupants.TryGetValue(key, out var existing) &&
                        (DateTime.UtcNow - existing.AttachedSinceUtc).TotalSeconds < ExplicitClaimGraceSeconds)
                    {
                        continue;
                    }
                    _explicitClaims.Remove(key);
                    if (_occupants.Remove(key))
                    {
                        foreach (var reqKey in _requests.Keys.ToList())
                        {
                            var entry = _requests[reqKey];
                            if (string.Equals(entry.BusId, key, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(entry.State, "pending", StringComparison.OrdinalIgnoreCase))
                            {
                                _requests[reqKey] = entry with { State = "expired" };
                            }
                        }
                    }
                }
            }
        }
    }

    public bool TryGetOccupant(string busId, out DeviceOccupancyInfo info)
    {
        lock (_lock)
        {
            return _occupants.TryGetValue((busId ?? string.Empty).Trim(), out info!);
        }
    }

    public Dictionary<string, DeviceOccupancyInfo> GetOccupancySnapshot()
    {
        lock (_lock)
        {
            return new Dictionary<string, DeviceOccupancyInfo>(_occupants, StringComparer.OrdinalIgnoreCase);
        }
    }

    public (bool Created, ReleaseRequestEntry? Entry, string Message) CreateReleaseRequest(
        string busId,
        string? deviceName,
        string? requesterName,
        string? requesterIp)
    {
        var key = (busId ?? string.Empty).Trim();
        var cleanReqIp = SanitizeLabel(requesterIp, 64);
        var cleanReqName = SanitizeLabel(requesterName, 64);
        if (string.IsNullOrEmpty(cleanReqName))
            cleanReqName = !string.IsNullOrEmpty(cleanReqIp) ? cleanReqIp : "Another user";
        var cleanDevName = SanitizeLabel(deviceName, 64);
        if (string.IsNullOrEmpty(cleanDevName))
            cleanDevName = key;

        lock (_lock)
        {
            PruneExpiredLocked();
            if (!_occupants.TryGetValue(key, out var occ))
                return (false, null, "Device is not currently in use");

            var now = DateTime.UtcNow;
            var dup = _requests.Values.FirstOrDefault(r =>
                string.Equals(r.BusId, key, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.State, "pending", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(r.RequesterIp, cleanReqIp, StringComparison.OrdinalIgnoreCase) &&
                (now - r.RequestedAtUtc).TotalSeconds < DuplicateWindowSeconds);
            if (dup != null)
                return (true, dup, "Release request already pending");

            if (_requests.Values.Count(r => string.Equals(r.State, "pending", StringComparison.OrdinalIgnoreCase)) >= MaxPendingRequests)
            {
                var oldest = _requests.Values
                    .Where(r => string.Equals(r.State, "pending", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(r => r.RequestedAtUtc)
                    .FirstOrDefault();
                if (oldest != null)
                    _requests.Remove(oldest.RequestId);
            }

            var reqId = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            var entry = new ReleaseRequestEntry(
                reqId,
                key,
                cleanDevName,
                cleanReqName,
                cleanReqIp,
                occ.HolderName,
                occ.HolderIp,
                now,
                "pending");
            _requests[reqId] = entry;
            return (true, entry, "Release request queued");
        }
    }

    public List<ReleaseRequestEntry> PollRequestsForHolder(string? holderName, string? holderIp)
    {
        var cleanName = SanitizeLabel(holderName, 64);
        var cleanIp = SanitizeLabel(holderIp, 64);
        lock (_lock)
        {
            PruneExpiredLocked();
            return _requests.Values
                .Where(r =>
                    string.Equals(r.State, "pending", StringComparison.OrdinalIgnoreCase) &&
                    ((!string.IsNullOrEmpty(cleanIp) && !string.IsNullOrEmpty(r.HolderIp) &&
                      string.Equals(r.HolderIp, cleanIp, StringComparison.OrdinalIgnoreCase)) ||
                     (!string.IsNullOrEmpty(cleanName) && !string.IsNullOrEmpty(r.HolderName) &&
                      string.Equals(r.HolderName, cleanName, StringComparison.OrdinalIgnoreCase))))
                .OrderBy(r => r.RequestedAtUtc)
                .ToList();
        }
    }

    public (bool Found, ReleaseRequestEntry? Entry) RespondToRequest(string requestId, bool accept)
    {
        var key = (requestId ?? string.Empty).Trim();
        lock (_lock)
        {
            PruneExpiredLocked();
            if (!_requests.TryGetValue(key, out var entry))
                return (false, null);

            if (!string.Equals(entry.State, "pending", StringComparison.OrdinalIgnoreCase))
                return (true, entry);

            var updated = entry with { State = accept ? "accepted" : "declined" };
            _requests[key] = updated;
            return (true, updated);
        }
    }

    public ReleaseRequestEntry? GetRequestStatus(string requestId)
    {
        var key = (requestId ?? string.Empty).Trim();
        lock (_lock)
        {
            PruneExpiredLocked();
            return _requests.TryGetValue(key, out var entry) ? entry : null;
        }
    }

    private void PruneExpiredLocked()
    {
        var now = DateTime.UtcNow;
        foreach (var id in _requests.Keys.ToList())
        {
            var entry = _requests[id];
            var age = (now - entry.RequestedAtUtc).TotalSeconds;
            if (string.Equals(entry.State, "pending", StringComparison.OrdinalIgnoreCase) && age > RequestTtlSeconds)
            {
                _requests[id] = entry with { State = "expired" };
            }
            else if (age > RequestTtlSeconds * 5)
            {
                _requests.Remove(id);
            }
        }
    }
}
