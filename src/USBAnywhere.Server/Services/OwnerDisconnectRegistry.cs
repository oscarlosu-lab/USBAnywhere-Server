using System;
using System.Collections.Generic;
using System.Net;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Clients reconnect by themselves a couple of seconds after losing a device. This remembers which client the
/// owner has just disconnected, so the device really becomes free instead of going straight back to it.
/// </summary>
public sealed class OwnerDisconnectRegistry
{
    public static readonly TimeSpan HandOverTime = TimeSpan.FromMinutes(5);

    private readonly object _lock = new();
    private readonly Dictionary<string, (IPAddress Client, DateTime? UntilUtc)> _blocked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _handedOver = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTime> _utcNow;

    public OwnerDisconnectRegistry(Func<DateTime>? utcNow = null) => _utcNow = utcNow ?? (() => DateTime.UtcNow);

    /// <summary>The device stays shared: keep this client away long enough for another one to take it.</summary>
    public void HandOver(string busId, string? clientIp)
    {
        lock (_lock) _handedOver.Add(busId);
        Block(busId, clientIp, _utcNow() + HandOverTime);
    }

    /// <summary>True from the moment the owner freed the device until any client takes it again.</summary>
    public bool WasHandedOver(string busId)
    {
        lock (_lock) return _handedOver.Contains(busId);
    }

    /// <summary>The owner stopped sharing: this client may not share it again by itself.</summary>
    public void StopSharing(string busId, string? clientIp)
    {
        lock (_lock) _handedOver.Remove(busId);
        Block(busId, clientIp, null);
    }

    /// <summary>The owner shared the device again: everybody is welcome.</summary>
    public void Clear(string busId)
    {
        lock (_lock)
        {
            _blocked.Remove(busId);
            _handedOver.Remove(busId);
        }
    }

    /// <summary>Once another client has taken the device, the previous one is back to normal.</summary>
    public void OnAttached(string busId, string? clientIp)
    {
        lock (_lock)
        {
            _handedOver.Remove(busId);
            if (_blocked.TryGetValue(busId, out var entry) && !entry.Client.Equals(Normalize(clientIp)))
                _blocked.Remove(busId);
        }
    }

    public bool IsBlocked(string busId, IPAddress? client)
    {
        if (client == null) return false;
        lock (_lock)
        {
            if (!_blocked.TryGetValue(busId, out var entry)) return false;
            if (entry.UntilUtc <= _utcNow())
            {
                _blocked.Remove(busId);
                return false;
            }
            return entry.Client.Equals(Normalize(client));
        }
    }

    private void Block(string busId, string? clientIp, DateTime? untilUtc)
    {
        // Loopback means a local port forward: blocking it would shut out every client that comes through it.
        if (Normalize(clientIp) is not { } client || IPAddress.IsLoopback(client)) return;
        lock (_lock) _blocked[busId] = (client, untilUtc);
    }

    public static IPAddress? Normalize(string? ip) => IPAddress.TryParse(ip, out var parsed) ? Normalize(parsed) : null;

    public static IPAddress Normalize(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
}
