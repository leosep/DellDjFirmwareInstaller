using System.Runtime.InteropServices;

namespace DellDjFirmwareInstaller.Services;

/// <summary>
/// User-mode WinUSB transport for the Dell DJ 20 GB Gen 2 recovery interface
/// (USB\VID_041E&amp;PID_4126). The bundled INF binds the Microsoft-signed inbox
/// winusb.sys to the device and exposes interface GUID
/// {8F2C7C1E-4B6A-4F0D-9C2E-6A1B5D3F7E90}.
///
/// This class is a direct port of the hardware-validated probe that flashed the
/// player on 2026-12-19. Safety rules baked in:
///   - every handle is opened with FILE_FLAG_OVERLAPPED;
///   - pending bulk reads/writes are never cancelled, aborted, or reset during the
///     flash flow: on timeout the operation is left pending and the device is poisoned;
///   - control transfers (session open/close) may cancel on timeout.
/// </summary>
public sealed class WinUsbRecoveryDevice : IDisposable
{
    public static readonly Guid InterfaceGuid = new("8F2C7C1E-4B6A-4F0D-9C2E-6A1B5D3F7E90");
    public static readonly Guid LegacyRecoveryInterfaceGuid = new("34C231E1-8123-4dc3-8772-4583A58CA39A");

    private const int DIGCF_PRESENT = 0x02;
    private const int DIGCF_DEVICEINTERFACE = 0x10;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    public const int ERROR_IO_PENDING = 997;
    public const int ERROR_TIMEOUT = 1460;
    public const int ERROR_SEM_TIMEOUT = 121;
    public const int ERROR_OPERATION_ABORTED = 995;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, int memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize, out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEventW(IntPtr attr, bool manualReset, bool initialState, IntPtr name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr h, uint ms);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(IntPtr hFile, IntPtr overlapped, out uint transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(IntPtr hFile, IntPtr overlapped);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct USB_INTERFACE_DESCRIPTOR
    {
        public byte bLength, bDescriptorType, bInterfaceNumber, bAlternateSetting, bNumEndpoints;
        public byte bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, iInterface;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINUSB_PIPE_INFORMATION
    {
        public int PipeType;
        public byte PipeId;
        public ushort MaximumPacketSize;
        public byte Interval;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WINUSB_SETUP_PACKET
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Initialize(IntPtr deviceHandle, out IntPtr interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Free(IntPtr interfaceHandle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_QueryInterfaceSettings(IntPtr interfaceHandle, byte alt, out USB_INTERFACE_DESCRIPTOR desc);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_QueryPipe(IntPtr interfaceHandle, byte alt, byte pipeIndex, out WINUSB_PIPE_INFORMATION info);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ControlTransfer(IntPtr ih, WINUSB_SETUP_PACKET setup, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_WritePipe(IntPtr ih, byte pipeId, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ReadPipe(IntPtr ih, byte pipeId, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ResetPipe(IntPtr ih, byte pipeId);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_AbortPipe(IntPtr ih, byte pipeId);

    private IntPtr _file = new(-1);
    private IntPtr _winusb = IntPtr.Zero;
    private bool _poisoned;

    // Pending asynchronous read state.
    private IntPtr _rdOv = IntPtr.Zero, _rdEv = IntPtr.Zero;
    private GCHandle _rdGch;
    private byte[]? _rdBuf;
    private uint _rdXfer;
    private bool _rdPending, _rdSyncDone;
    private bool _rdCallOk;
    private int _rdCallErr;

    public string DevicePath { get; private set; } = "";
    public byte BulkOutPipe { get; private set; }
    public byte BulkInPipe { get; private set; }
    public ushort BulkOutMaxPacket { get; private set; }
    public ushort BulkInMaxPacket { get; private set; }
    public bool IsPoisoned => _poisoned;

    public static List<string> EnumerateInterfacePaths()
    {
        var result = new List<string>();
        Guid g = InterfaceGuid;
        IntPtr set = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return result;
        try
        {
            for (int i = 0; ; i++)
            {
                var did = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did)) break;
                SetupDiGetDeviceInterfaceDetailW(set, ref did, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                if (req <= 0) continue;
                IntPtr buf = Marshal.AllocHGlobal(req);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize is 8 on x64, 6 on x86; path follows at offset 4.
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetailW(set, ref did, buf, req, out req, IntPtr.Zero))
                    {
                        string? path = Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
                        if (!string.IsNullOrEmpty(path)) result.Add(path);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return result;
    }

    private static IntPtr AllocOverlapped(IntPtr ev)
    {
        int size = IntPtr.Size == 8 ? 32 : 20;
        IntPtr ov = Marshal.AllocHGlobal(size);
        for (int i = 0; i < size; i++) Marshal.WriteByte(ov, i, 0);
        if (IntPtr.Size == 8) Marshal.WriteIntPtr(ov, 24, ev);
        else Marshal.WriteIntPtr(ov, 16, ev);
        return ov;
    }

    public void Open(string? path = null)
    {
        var paths = EnumerateInterfacePaths();
        if (path == null)
        {
            if (paths.Count == 0)
                throw new InvalidOperationException("No WinUSB recovery interface found. Connect the player in recovery mode (PID_4126) and install the WinUSB driver package.");
            path = paths[0];
        }

        DevicePath = path;
        _file = CreateFileW(DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (_file == new IntPtr(-1))
            throw new InvalidOperationException($"CreateFile failed for '{DevicePath}' (error {Marshal.GetLastWin32Error()}).");
        if (!WinUsb_Initialize(_file, out _winusb))
        {
            int err = Marshal.GetLastWin32Error();
            CloseHandle(_file);
            _file = new IntPtr(-1);
            throw new InvalidOperationException($"WinUsb_Initialize failed (error {err}).");
        }
    }

    public bool QueryPipes(out USB_INTERFACE_DESCRIPTOR desc, out List<WINUSB_PIPE_INFORMATION> pipes)
    {
        pipes = new List<WINUSB_PIPE_INFORMATION>();
        desc = default;
        BulkOutPipe = 0;
        BulkInPipe = 0;
        if (_winusb == IntPtr.Zero || !WinUsb_QueryInterfaceSettings(_winusb, 0, out desc)) return false;
        for (byte i = 0; i < 32; i++)
        {
            if (!WinUsb_QueryPipe(_winusb, 0, i, out var pi)) break;
            pipes.Add(pi);
            // Bulk transfer type is 2. Expected endpoints: OUT 0x01, IN 0x82.
            if (pi.PipeType == 2 && pi.PipeId == 0x01) { BulkOutPipe = pi.PipeId; BulkOutMaxPacket = pi.MaximumPacketSize; }
            if (pi.PipeType == 2 && pi.PipeId == 0x82) { BulkInPipe = pi.PipeId; BulkInMaxPacket = pi.MaximumPacketSize; }
        }
        return BulkOutPipe != 0 && BulkInPipe != 0;
    }

    public void SetPipeTimeout(byte pipeId, uint timeoutMs)
    {
        if (_winusb == IntPtr.Zero) return;
        IntPtr p = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(p, unchecked((int)timeoutMs));
            WinUsb_SetPipePolicy(_winusb, pipeId, 0x03 /* PIPE_TRANSFER_TIMEOUT */, 4, p);
        }
        finally
        {
            Marshal.FreeHGlobal(p);
        }
    }

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_SetPipePolicy(IntPtr ih, byte pipeId, uint policyType, uint valueLength, IntPtr value);

    /// <summary>
    /// Vendor control transfer (session open 0xfd / close 0xfe). Cancels on timeout
    /// unless <paramref name="cancelOnTimeout"/> is false (used after the post-flash
    /// status read, where the player may legitimately stop answering).
    /// </summary>
    public bool Control(byte requestType, byte request, ushort value, ushort index, byte[]? data, out int err,
        int timeoutMs = 5000, bool cancelOnTimeout = true)
    {
        err = 0;
        if (_winusb == IntPtr.Zero) { err = 6; return false; }
        uint len = (uint)(data?.Length ?? 0);
        var setup = new WINUSB_SETUP_PACKET { RequestType = requestType, Request = request, Value = value, Index = index, Length = (ushort)len };
        byte[] buf = data ?? Array.Empty<byte>();
        if (buf.Length == 0) buf = new byte[1];
        IntPtr ev = CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
        IntPtr ov = AllocOverlapped(ev);
        var gch = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            IntPtr ptr = gch.AddrOfPinnedObject();
            bool callOk = WinUsb_ControlTransfer(_winusb, setup, ptr, len, out uint callXfer, ov);
            int callErr = callOk ? 0 : Marshal.GetLastWin32Error();
            uint xfer;
            if (callOk)
            {
                xfer = callXfer;
            }
            else if (callErr != ERROR_IO_PENDING)
            {
                err = callErr;
                return false;
            }
            else
            {
                uint w = WaitForSingleObject(ev, (uint)Math.Max(0, timeoutMs));
                if (w != 0)
                {
                    err = ERROR_TIMEOUT;
                    if (cancelOnTimeout)
                    {
                        CancelIoEx(_file, ov);
                        WaitForSingleObject(ev, 2000);
                    }
                    return false;
                }
                bool g = GetOverlappedResult(_file, ov, out xfer, false);
                err = g ? 0 : Marshal.GetLastWin32Error();
                if (!g) return false;
            }

            if (data != null && xfer > 0)
                Marshal.Copy(ptr, data, 0, (int)Math.Min(xfer, (uint)data.Length));
            return true;
        }
        finally
        {
            gch.Free();
            Marshal.FreeHGlobal(ov);
            CloseHandle(ev);
        }
    }

    /// <summary>
    /// Bulk OUT write. On timeout the operation is intentionally left pending: the
    /// pinned buffer, OVERLAPPED and event are not freed, and the device is poisoned.
    /// No cancel, abort, or pipe reset is ever issued from here.
    /// </summary>
    public bool Write(byte[] data, int timeoutMs, out int err)
    {
        err = 0;
        if (_winusb == IntPtr.Zero || _poisoned) { err = 6; return false; }
        IntPtr ev = CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
        IntPtr ov = AllocOverlapped(ev);
        var gch = GCHandle.Alloc(data, GCHandleType.Pinned);
        bool leaked = false;
        try
        {
            IntPtr ptr = gch.AddrOfPinnedObject();
            bool callOk = WinUsb_WritePipe(_winusb, BulkOutPipe, ptr, (uint)data.Length, out uint callXfer, ov);
            int callErr = callOk ? 0 : Marshal.GetLastWin32Error();
            uint xfer;
            if (callOk)
            {
                xfer = callXfer;
            }
            else if (callErr != ERROR_IO_PENDING)
            {
                err = callErr;
                return false;
            }
            else
            {
                uint w = WaitForSingleObject(ev, (uint)Math.Max(0, timeoutMs));
                if (w != 0)
                {
                    leaked = true;
                    _poisoned = true;
                    err = ERROR_TIMEOUT;
                    return false;
                }
                bool g = GetOverlappedResult(_file, ov, out xfer, false);
                err = g ? 0 : Marshal.GetLastWin32Error();
                if (!g) return false;
            }

            if (xfer != data.Length)
            {
                err = 31; // ERROR_GEN_FAILURE
                return false;
            }
            return true;
        }
        finally
        {
            if (!leaked)
            {
                gch.Free();
                Marshal.FreeHGlobal(ov);
                CloseHandle(ev);
            }
        }
    }

    /// <summary>
    /// Arms a pending bulk IN read. Always call before writing the request frame.
    /// </summary>
    public void ReadBegin(int maxLen)
    {
        if (_winusb == IntPtr.Zero || _poisoned) throw new InvalidOperationException("The WinUSB device is not usable.");
        _rdBuf = new byte[maxLen];
        _rdGch = GCHandle.Alloc(_rdBuf, GCHandleType.Pinned);
        _rdEv = CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
        _rdOv = AllocOverlapped(_rdEv);
        _rdPending = false;
        _rdSyncDone = false;
        _rdXfer = 0;
        IntPtr ptr = _rdGch.AddrOfPinnedObject();
        _rdCallOk = WinUsb_ReadPipe(_winusb, BulkInPipe, ptr, (uint)maxLen, out uint callXfer, _rdOv);
        _rdCallErr = _rdCallOk ? 0 : Marshal.GetLastWin32Error();
        if (_rdCallOk)
        {
            _rdXfer = callXfer;
            _rdSyncDone = true;
        }
        else if (_rdCallErr == ERROR_IO_PENDING)
        {
            _rdPending = true;
        }
    }

    /// <summary>
    /// Waits for the read armed by <see cref="ReadBegin"/>. With
    /// <paramref name="leavePendingOnTimeout"/> the operation is never cancelled or
    /// aborted: it is left pending and the device is poisoned.
    /// </summary>
    public byte[]? ReadWait(int timeoutMs, bool leavePendingOnTimeout, out int err)
    {
        err = 0;
        if (_rdBuf == null) { err = 87; return null; }
        byte[]? result = null;
        uint xfer = _rdXfer;
        bool leaked = false;

        if (_rdSyncDone)
        {
            result = new byte[xfer];
            Array.Copy(_rdBuf, result, (int)xfer);
        }
        else if (!_rdPending)
        {
            err = _rdCallErr;
        }
        else
        {
            uint w = WaitForSingleObject(_rdEv, (uint)Math.Max(0, timeoutMs));
            if (w != 0)
            {
                err = ERROR_TIMEOUT;
                if (leavePendingOnTimeout)
                {
                    leaked = true;
                    _poisoned = true;
                }
                else
                {
                    CancelIoEx(_file, _rdOv);
                    bool done = WaitForSingleObject(_rdEv, 2000) == 0;
                    if (!done)
                    {
                        WinUsb_AbortPipe(_winusb, BulkInPipe);
                        done = WaitForSingleObject(_rdEv, 2000) == 0;
                    }
                    if (done) GetOverlappedResult(_file, _rdOv, out _, false);
                    else leaked = true;
                }
            }
            else
            {
                bool g = GetOverlappedResult(_file, _rdOv, out xfer, false);
                err = g ? 0 : Marshal.GetLastWin32Error();
                if (g)
                {
                    result = new byte[xfer];
                    Array.Copy(_rdBuf, result, (int)xfer);
                }
            }
        }

        if (!leaked)
        {
            if (_rdGch.IsAllocated) _rdGch.Free();
            if (_rdOv != IntPtr.Zero) Marshal.FreeHGlobal(_rdOv);
            if (_rdEv != IntPtr.Zero) CloseHandle(_rdEv);
        }
        _rdBuf = null;
        _rdOv = IntPtr.Zero;
        _rdEv = IntPtr.Zero;
        _rdPending = false;
        _rdSyncDone = false;
        return result;
    }

    public void Dispose()
    {
        if (_winusb != IntPtr.Zero)
        {
            WinUsb_Free(_winusb);
            _winusb = IntPtr.Zero;
        }
        if (_file != new IntPtr(-1))
        {
            CloseHandle(_file);
            _file = new IntPtr(-1);
        }
    }
}
