// USBAnywhere Server - Endpoint packet sizes learned from the descriptors that pass through a session
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Knows the max packet size of every endpoint, so bulk OUT transfers flagged URB_ZERO_PACKET can be
/// terminated with a zero-length packet. Fed by the configuration descriptors the client itself reads.
/// </summary>
public sealed class UsbEndpointMap
{
    private const byte DescriptorConfiguration = 0x02;
    private const byte DescriptorInterface = 0x04;
    private const byte DescriptorEndpoint = 0x05;

    private readonly object _lock = new();
    private readonly Dictionary<(byte Interface, byte Alternate, byte Endpoint), ushort> _sizes = new();
    private readonly Dictionary<byte, byte> _activeAlternates = new();

    public static bool IsGetConfigurationDescriptor(ReadOnlySpan<byte> setup) =>
        setup.Length == 8 && setup[0] == 0x80 && setup[1] == 0x06 && setup[3] == DescriptorConfiguration;

    /// <summary>Learns a complete configuration descriptor; partial reads (wLength = 9) are ignored.</summary>
    public bool Learn(ReadOnlySpan<byte> descriptor)
    {
        if (descriptor.Length < 9 || descriptor[1] != DescriptorConfiguration)
            return false;
        int total = BinaryPrimitives.ReadUInt16LittleEndian(descriptor.Slice(2, 2));
        if (total <= 9 || total > descriptor.Length)
            return false;

        lock (_lock)
        {
            byte iface = 0, alternate = 0;
            for (int pos = 0; pos + 2 <= total;)
            {
                int length = descriptor[pos];
                if (length < 2 || pos + length > total)
                    break;
                byte type = descriptor[pos + 1];
                if (type == DescriptorInterface && length >= 9)
                {
                    iface = descriptor[pos + 2];
                    alternate = descriptor[pos + 3];
                }
                else if (type == DescriptorEndpoint && length >= 7)
                {
                    ushort raw = BinaryPrimitives.ReadUInt16LittleEndian(descriptor.Slice(pos + 4, 2));
                    _sizes[(iface, alternate, descriptor[pos + 2])] = (ushort)(raw & 0x07FF);
                }
                pos += length;
            }
        }
        return true;
    }

    public void OnSetConfiguration()
    {
        lock (_lock) _activeAlternates.Clear();
    }

    public void OnSetInterface(byte iface, byte alternate)
    {
        lock (_lock) _activeAlternates[iface] = alternate;
    }

    public ushort GetMaxPacketSize(byte endpointAddress)
    {
        lock (_lock)
        {
            foreach (var (key, size) in _sizes)
            {
                if (key.Endpoint == endpointAddress &&
                    key.Alternate == _activeAlternates.GetValueOrDefault(key.Interface))
                    return size;
            }
            return 0;
        }
    }
}
