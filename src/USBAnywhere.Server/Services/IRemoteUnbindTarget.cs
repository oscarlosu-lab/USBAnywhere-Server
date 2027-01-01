using System.Threading.Tasks;

namespace USBAnywhere.Server.Services;

/// <summary>What the control channel needs from the USB service to answer a remote UNBIND.</summary>
public interface IRemoteUnbindTarget
{
    /// <summary>Address of the client using the device right now, or null when nobody is.</summary>
    string? GetAttachedClientIp(string busId);

    /// <summary>Ends the client session and keeps the device shared.</summary>
    bool DisconnectClient(string busId);

    /// <summary>Ends the client session and stops sharing the device.</summary>
    Task<bool> UnbindDeviceAsync(string busId);
}
