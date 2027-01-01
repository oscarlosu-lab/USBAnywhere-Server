using System.ComponentModel;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class DriverStartTests
{
    private const int FileNotFound = 2;
    private const int AccessDenied = 5;

    [Fact]
    public void RunningDriver_IsOpenedWithoutStartingIt()
    {
        int starts = 0;
        Assert.Equal("ok", VBoxUsbCaptureManager.OpenStartingDriver(() => "ok", () => { starts++; return true; }));
        Assert.Equal(0, starts);
    }

    [Fact]
    public void StoppedDriver_IsStartedAndOpened()
    {
        bool running = false;
        string Open() => running ? "ok" : throw new Win32Exception(FileNotFound);
        Assert.Equal("ok", VBoxUsbCaptureManager.OpenStartingDriver(Open, () => running = true));
    }

    [Theory]
    [InlineData(FileNotFound, 1)]
    [InlineData(AccessDenied, 0)]
    public void Failure_IsReportedWithoutLooping(int error, int expectedStarts)
    {
        int opens = 0, starts = 0;
        string Open() { opens++; throw new Win32Exception(error); }
        var ex = Assert.Throws<Win32Exception>(() => VBoxUsbCaptureManager.OpenStartingDriver(Open, () => { starts++; return false; }));
        Assert.Equal(error, ex.NativeErrorCode);
        Assert.Equal(1, opens);
        Assert.Equal(expectedStarts, starts);
    }
}
