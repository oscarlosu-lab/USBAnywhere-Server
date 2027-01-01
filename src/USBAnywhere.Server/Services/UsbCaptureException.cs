namespace USBAnywhere.Server.Services;

public enum UsbCaptureFailure
{
    /// <summary>A program or service on this PC keeps the device open and Windows refuses to let it go.</summary>
    InUseOnHost,
    /// <summary>The server is not running as administrator, so it cannot switch the USB driver.</summary>
    NeedsAdministrator
}

/// <summary>A shared device could not be taken from this PC, for a reason its owner can fix.</summary>
public sealed class UsbCaptureException(UsbCaptureFailure failure, string message) : Exception(message)
{
    public UsbCaptureFailure Failure { get; } = failure;
}
