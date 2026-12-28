// USBAnywhere Server - Persistent set of shared USB devices
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Collections.Generic;
using System.Linq;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Shares are bound to the device instance, never to the bus ID: whatever is plugged later into the same port
/// must not become reachable from the network just because its predecessor was shared.
/// </summary>
public sealed class SharedDeviceRegistry
{
    private readonly object _lock = new();
    private readonly HashSet<string> _instanceIds;
    private readonly Action<List<string>> _persist;

    public SharedDeviceRegistry(IEnumerable<string>? initial, Action<List<string>> persist)
    {
        _instanceIds = new HashSet<string>(
            (initial ?? Array.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)),
            StringComparer.OrdinalIgnoreCase);
        _persist = persist;
    }

    public bool IsShared(string instanceId)
    {
        lock (_lock) return _instanceIds.Contains(instanceId);
    }

    public void Add(params string[] instanceIds)
    {
        lock (_lock)
        {
            int before = _instanceIds.Count;
            _instanceIds.UnionWith(instanceIds.Where(id => !string.IsNullOrWhiteSpace(id)));
            if (_instanceIds.Count != before) PersistLocked();
        }
    }

    public void Remove(string instanceId)
    {
        lock (_lock)
        {
            if (_instanceIds.Remove(instanceId)) PersistLocked();
        }
    }

    private void PersistLocked() =>
        _persist(_instanceIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList());
}
