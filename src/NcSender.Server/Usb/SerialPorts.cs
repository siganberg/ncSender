using System.IO.Ports;

namespace NcSender.Server.Usb;

public static class SerialPorts
{
    /// <summary>
    /// Closes a serial port so that its handle is really given back.
    ///
    /// SerialPort.Close() flushes before it closes. When the device has gone
    /// (unplugged, or rebooting after a firmware update) the flush throws, the
    /// close never happens, and the dead port stays open in this process. On
    /// macOS a device cannot come back while its old port is still held, so
    /// it stayed missing until ncSender was restarted. Closing the stream
    /// directly skips the flush.
    /// </summary>
    public static void Release(SerialPort? port)
    {
        if (port is null) return;
        Stream? stream = null;
        try { if (port.IsOpen) stream = port.BaseStream; } catch { /* already closed */ }
        try { port.Close(); } catch { /* the flush failed: the device is gone */ }
        try { stream?.Dispose(); } catch { /* best effort */ }
    }
}
