/*
 * USBAnywhere Server - Security Helpers
 * Copyright (c) 2025-2026 oscarlosu-lab
 * https://github.com/oscarlosu-lab/USBAnywhere-Server
 */

using System.IO;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

using USBAnywhere.Server.Models;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Security utilities for input validation and sanitization.
/// </summary>
public static class SecurityHelper
{
    public static bool IsValidBindAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var s = value.Trim();
        if (s is "0.0.0.0" or "::" or "*" or "any") return true;
        return IPAddress.TryParse(s, out _);
    }

    public static IPAddress ResolveBindAddress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return IPAddress.Any;
        var s = value.Trim();
        if (s is "0.0.0.0" or "*" or "any") return IPAddress.Any;
        if (s == "::") return IPAddress.IPv6Any;
        return IPAddress.TryParse(s, out var addr) ? addr : IPAddress.Any;
    }
    public static bool IsValidBusId(string? busId)
    {
        if (string.IsNullOrWhiteSpace(busId)) return false;
        return Regex.IsMatch(busId, @"^\d+-[\d.]+$");
    }

    public static string SanitizeArgument(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return string.Empty;
        return Regex.Replace(arg, @"[^a-zA-Z0-9\-._]", "");
    }

    public static bool IsSafePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        if (path.Contains("..") || path.Contains("//") || path.Contains("\\\\"))
            return false;

        if (path.Contains(';') || path.Contains('&') || path.Contains('|') || 
            path.Contains('$') || path.Contains('`'))
            return false;

        return true;
    }

    /// <summary>
    /// Restricts file access on Windows to the current user, LocalSystem, and Builtin Administrators.
    /// </summary>
    public static void ApplyOwnerOnlyAcl(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !OperatingSystem.IsWindows() || !File.Exists(filePath))
            return;

        try
        {
            var info = new FileInfo(filePath);
            var security = info.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            foreach (FileSystemAccessRule existing in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                security.RemoveAccessRuleSpecific(existing);
            }

            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User != null)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    identity.User, FileSystemRights.FullControl, AccessControlType.Allow));
            }
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, AccessControlType.Allow));

            info.SetAccessControl(security);
        }
        catch
        {
            // Best-effort hardening on restricted/non-NTFS filesystems.
        }
    }

    /// <summary>
    /// Resolves the local upstream target IP matching the configured bind address.
    /// Avoids forwarding to loopback when the server is bound to a specific interface IP.
    /// </summary>
    public static IPAddress ResolveLocalUpstreamAddress(string? bindAddress)
    {
        var bindIp = ResolveBindAddress(bindAddress);
        if (Equals(bindIp, IPAddress.Any))
            return IPAddress.Loopback;
        if (Equals(bindIp, IPAddress.IPv6Any))
            return IPAddress.IPv6Loopback;
        return bindIp;
    }

    /// <summary>
    /// Evaluates the configured IP whitelist consistently for direct TCP, TLS tunnel, and port forwarder clients.
    /// </summary>
    public static bool IsRemoteClientAllowed(IPEndPoint? remoteEp, AppSettings? settings = null)
    {
        settings ??= SettingsService.Current;
        if (!settings.WhitelistEnabled)
            return true;
        if (remoteEp == null)
            return false;

        var addr = remoteEp.Address.IsIPv4MappedToIPv6
            ? remoteEp.Address.MapToIPv4()
            : remoteEp.Address;
        if (IPAddress.IsLoopback(addr))
            return true;

        string ipText = addr.ToString();
        return settings.WhitelistedIPs != null &&
               settings.WhitelistedIPs.Any(w => !string.IsNullOrWhiteSpace(w) && string.Equals(w.Trim(), ipText, StringComparison.OrdinalIgnoreCase));
    }
}
