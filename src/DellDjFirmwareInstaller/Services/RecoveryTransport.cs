using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using DellDjFirmwareInstaller.Models;
using Microsoft.Win32.SafeHandles;

namespace DellDjFirmwareInstaller.Services;

public sealed record TxItem(int Length, byte[] Data, int Type);
public sealed record RxItem(int Capacity, byte[] Buffer, int Type);

/// <summary>
/// Capa de transporte del protocolo de recuperacion, portada de las funciones
/// 0x411fb0-0x412e70 y 0x414720-0x414e90 de PDJ_A02.exe (v2.20.07).
/// Solo se usa en la sonda de diagnostico; el flasheo no se dispara aqui.
/// </summary>
public sealed class RecoveryContext : IDisposable
{
    public const uint IoctlGetWriteChunk = 0x222000;
    public const uint IoctlGetBufferSize = 0x222004;
    public const uint IoctlArmAsync = 0x222030;
    public const uint IoctlGetMode = 0x222028;
    public const uint IoctlGetTimeout = 0x222014;
    public const uint IoctlGetTransferLimit = 0x222024;
    public const uint IoctlAsyncStart = 0x222008;
    public const uint IoctlAsyncStop = 0x22200C;

    private const int RingSize = 0x2000;
    private readonly SafeFileHandle _handle;
    private readonly byte[] _tx = new byte[RingSize];
    private int _txUsed;
    private readonly byte[] _rx = new byte[RingSize];
    private int _rxPos;
    private int _rxLen;

    public string Path { get; }
    public int WriteChunkSize { get; private set; }
    public int BufferSize { get; private set; }
    public int Mode { get; private set; }
    public int Timeout { get; private set; }
    public int TransferLimit { get; private set; }

    private RecoveryContext(string path, SafeFileHandle handle)
    {
        Path = path;
        _handle = handle;
    }

    public static RecoveryContext Open(string devicePath)
    {
        // CreateFileA(path, GENERIC_READ|GENERIC_WRITE, 0, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL)
        var handle = Native.CreateFileW(devicePath, 0xC0000000, 0, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(err, $"CreateFile fallo para '{devicePath}' (error {err}).");
        }

        var ctx = new RecoveryContext(devicePath, handle);
        try
        {
            // 0x222030 "UWIN": arma el camino asincrono del driver. El actualizador ignora el resultado.
            byte[] uwin = "UWIN"u8.ToArray();
            Native.DeviceIoControl(handle, IoctlArmAsync, uwin, uwin.Length, null, 0, out _, IntPtr.Zero);

            ctx.BufferSize = ctx.IoctlIn(IoctlGetBufferSize);
            ctx.WriteChunkSize = ctx.IoctlIn(IoctlGetWriteChunk);
            ctx.Mode = ctx.IoctlIn(IoctlGetMode);
            ctx.Timeout = TryIoctlIn(ctx, IoctlGetTimeout);
            ctx.TransferLimit = TryIoctlIn(ctx, IoctlGetTransferLimit);
            if (ctx.BufferSize == 0) throw new IOException("El driver devolvio BufferSize=0.");
            if (ctx.WriteChunkSize == 0) throw new IOException("El driver devolvio WriteChunkSize=0.");
            return ctx;
        }
        catch
        {
            ctx.Dispose();
            throw;
        }
    }

    private static int TryIoctlIn(RecoveryContext ctx, uint code)
    {
        try { return ctx.IoctlIn(code); }
        catch { return 0; }
    }

    private int IoctlIn(uint code)
    {
        byte[] output = new byte[4];
        if (!Native.DeviceIoControl(_handle, code, null, 0, output, 4, out int returned, IntPtr.Zero) || returned != 4)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"DeviceIoControl 0x{code:X8} fallo.");
        return BitConverter.ToInt32(output, 0);
    }

    // ---------- Envio (0x4121e0) ----------

    public void SendItems(IReadOnlyList<TxItem> items)
    {
        int previousLength = 0;
        for (int idx = 0; idx < items.Count; idx++)
        {
            var item = items[idx];
            if (idx > 0 && (previousLength & 1) != 0)
                AppendBuffered(new byte[] { 0x00 }); // 0x412040: byte de relleno para alinear a 2

            byte[] data = item.Length >= 0 && item.Length <= item.Data.Length
                ? item.Data.AsSpan(0, item.Length).ToArray()
                : throw new ArgumentException("TxItem.Length invalido.");

            switch (item.Type)
            {
                case 0:
                    AppendBuffered(data);
                    break;
                case 1:
                    FlushTx();
                    WriteDirect(data, 0, data.Length);
                    break;
                default:
                    throw new NotSupportedException($"Tipo de item de envio no soportado: {item.Type}");
            }

            previousLength = data.Length;
        }

        FlushTx();
    }

    private void FlushTx()
    {
        if (_txUsed == 0) return;
        WriteDirect(_tx, 0, _txUsed);
        _txUsed = 0;
    }

    private void AppendBuffered(ReadOnlySpan<byte> data)
    {
        int offset = 0;
        while (offset < data.Length)
        {
            int space = RingSize - _txUsed;
            int n = Math.Min(space, data.Length - offset);
            data.Slice(offset, n).CopyTo(_tx.AsSpan(_txUsed, n));
            _txUsed += n;
            offset += n;
            if (_txUsed == RingSize) FlushTx();
        }
    }

    private void WriteDirect(byte[] data, int offset, int count)
    {
        // 0x412150: si (mode & 1) != 0, IOCTL 0x222008 antes y 0x22200c despues.
        if ((Mode & 1) != 0) IoctlRaw(IoctlAsyncStart);

        int chunk = WriteChunkSize > 0 ? WriteChunkSize : RingSize;
        int remaining = count;
        int pos = offset;
        while (remaining > 0)
        {
            int n = Math.Min(chunk, remaining);
            byte[] slice = n == data.Length ? data : data.AsSpan(pos, n).ToArray();
            if (!Native.WriteFile(_handle, slice, n, out int written, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteFile fallo en el envio de recuperacion.");
            if (written != n)
                throw new IOException($"WriteFile escribio {written} de {n} bytes.");
            pos += n;
            remaining -= n;
        }

        if ((Mode & 1) != 0) IoctlRaw(IoctlAsyncStop);
    }

    private void IoctlRaw(uint code)
    {
        Native.DeviceIoControl(_handle, code, null, 0, null, 0, out _, IntPtr.Zero);
    }

    // ---------- Recepcion (0x4123b0) ----------

    public void ReceiveItems(IReadOnlyList<RxItem> items)
    {
        int previousConsumed = 0;
        for (int idx = 0; idx < items.Count; idx++)
        {
            var item = items[idx];
            if (idx > 0 && (previousConsumed & 1) != 0)
                Discard(1); // relleno de alineacion

            int consumed = item.Type switch
            {
                0 => ReadExactItem(item),
                1 => ReadPrefixedByPrevious(item, items[idx - 1]),
                2 => ReadChunkGroup(item.Buffer, item.Capacity),
                3 => ReadChunkGroupsUntilTerminator(item.Buffer, item.Capacity),
                _ => throw new NotSupportedException($"Tipo de item de recepcion no soportado: {item.Type}")
            };
            previousConsumed = consumed;
        }
    }

    private int ReadExactItem(RxItem item)
    {
        int n = Math.Min(item.Capacity, item.Buffer.Length);
        ReadExact(item.Buffer.AsSpan(0, n));
        return n;
    }

    private int ReadPrefixedByPrevious(RxItem item, RxItem previous)
    {
        if (previous.Buffer.Length < 4) throw new IOException("Item previo demasiado corto para leer la longitud BE32.");
        uint expected = ((uint)previous.Buffer[0] << 24) | ((uint)previous.Buffer[1] << 16) |
                        ((uint)previous.Buffer[2] << 8) | previous.Buffer[3];
        if (expected > (uint)Math.Min(item.Capacity, item.Buffer.Length))
            throw new IOException($"El buffer del item ({item.Capacity}) es menor que la longitud esperada ({expected}).");
        ReadExact(item.Buffer.AsSpan(0, (int)expected));
        return (int)expected;
    }

    /// <summary>0x4124b0: grupos de [uint16 BE longitud][payload redondeado a par] hasta longitud 0.</summary>
    private int ReadChunkGroup(byte[] buffer, int capacity)
    {
        int total = 0;
        while (true)
        {
            if (total + 2 > capacity) throw new IOException("Buffer insuficiente para el prefijo de longitud (0x4124b0).");
            Span<byte> lenBytes = buffer.AsSpan(total, 2);
            ReadExact(lenBytes);
            int len = (lenBytes[0] << 8) | lenBytes[1];
            int rounded = (len + 1) & ~1;
            total += 2;

            if (rounded != 0)
            {
                if (total + rounded > capacity)
                    throw new IOException("Buffer insuficiente para el bloque de datos (0x4124b0).");
                ReadExact(buffer.AsSpan(total, rounded));
                total += rounded;
            }

            if (len == 0)
                return total;
        }
    }

    /// <summary>0x412560: repite grupos 0x4124b0 hasta que un grupo consume exactamente 2 bytes.</summary>
    private int ReadChunkGroupsUntilTerminator(byte[] buffer, int capacity)
    {
        int total = 0;
        while (true)
        {
            if (total >= capacity) throw new IOException("Buffer insuficiente (0x412560).");
            // Leemos el siguiente grupo sobre una vista desplazada del buffer.
            byte[] slice = new byte[capacity - total];
            int consumed = ReadChunkGroup(slice, slice.Length);
            Buffer.BlockCopy(slice, 0, buffer, total, consumed);
            total += consumed;
            if (consumed == 2) return total;
            if (consumed == 0) throw new IOException("Grupo vacio inesperado (0x412560).");
        }
    }

    private void ReadExact(Span<byte> destination)
    {
        int offset = 0;
        while (offset < destination.Length)
        {
            if (_rxLen == 0) RefillRx();
            int available = _rxLen - _rxPos;
            int n = Math.Min(available, destination.Length - offset);
            _rx.AsSpan(_rxPos, n).CopyTo(destination.Slice(offset, n));
            _rxPos += n;
            offset += n;
        }
    }

    private void Discard(int count)
    {
        int remaining = count;
        while (remaining > 0)
        {
            if (_rxLen == 0) RefillRx();
            int available = _rxLen - _rxPos;
            int n = Math.Min(available, remaining);
            _rxPos += n;
            remaining -= n;
        }
    }

    private void RefillRx()
    {
        if (!Native.ReadFile(_handle, _rx, RingSize, out int read, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadFile fallo en la recepcion de recuperacion.");
        _rxPos = 0;
        _rxLen = read;
        if (read == 0) throw new IOException("El dispositivo cerro el pipe de lectura (0 bytes).");
    }

    public void Dispose() => _handle.Dispose();
}

/// <summary>Sonda de solo lectura sobre las interfaces de dispositivo del modo recuperacion.</summary>
public static class RecoveryTransport
{
    public static readonly Guid RecoveryInterfaceGuid = new("34C231E1-8123-4dc3-8772-4583A58CA39A");
    public static readonly Guid AlternateInterfaceGuid = new("D91A9B63-413C-4e4b-8F27-DDF60B1F8A1C");

    public static TransportProbeResult ProbeDevice()
    {
        var paths = EnumerateCandidatePaths();
        var errors = new List<string>();
        if (paths.Count == 0)
            return new TransportProbeResult { Success = false, Message = "No se encontro ninguna interfaz de dispositivo de recuperacion ni ruta \\\\.\\CtJbFW." };

        foreach (string path in paths)
        {
            try
            {
                using var ctx = RecoveryContext.Open(path);
                return new TransportProbeResult
                {
                    Success = true,
                    Path = path,
                    WriteChunkSize = ctx.WriteChunkSize,
                    BufferSize = ctx.BufferSize,
                    Mode = ctx.Mode,
                    Timeout = ctx.Timeout,
                    TransferLimit = ctx.TransferLimit,
                    Message = $"Protocolo accesible. WriteChunk=0x{ctx.WriteChunkSize:X}, BufferSize=0x{ctx.BufferSize:X}, Mode={ctx.Mode}, Timeout={ctx.Timeout}, TransferLimit={ctx.TransferLimit}."
                };
            }
            catch (Exception ex)
            {
                errors.Add($"{path}: {ex.Message}");
            }
        }

        return new TransportProbeResult
        {
            Success = false,
            Message = "No se pudo abrir el dispositivo de recuperacion. " + string.Join(" | ", errors.Take(4))
        };
    }

    public static IReadOnlyList<string> EnumerateCandidatePaths()
    {
        var paths = new List<string>();
        foreach (var guid in new[] { RecoveryInterfaceGuid, AlternateInterfaceGuid })
        {
            try
            {
                foreach (string p in EnumerateInterfaces(guid))
                    if (!paths.Contains(p, StringComparer.OrdinalIgnoreCase))
                        paths.Add(p);
            }
            catch { /* enumeracion best-effort */ }
        }

        foreach (string fallback in new[] { @"\\.\CtJbFW", @"\\.\Jukebox", @"\\.\DellDJ", @"\\.\Dell DJ" })
            if (!paths.Contains(fallback, StringComparer.OrdinalIgnoreCase))
                paths.Add(fallback);

        return paths;
    }

    private static IEnumerable<string> EnumerateInterfaces(Guid interfaceGuid)
    {
        IntPtr set = Native.SetupDiGetClassDevsW(ref interfaceGuid, null, IntPtr.Zero,
            Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (set == new IntPtr(-1)) yield break;

        try
        {
            var data = new Native.SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<Native.SP_DEVICE_INTERFACE_DATA>() };
            for (uint index = 0; ; index++)
            {
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref interfaceGuid, index, ref data))
                    yield break;

                Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out int required, IntPtr.Zero);
                if (required <= 0) continue;

                IntPtr detail = Marshal.AllocHGlobal(required);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, required, out _, IntPtr.Zero))
                        continue;
                    string? path = Marshal.PtrToStringUni(detail + IntPtr.Size);
                    if (!string.IsNullOrWhiteSpace(path))
                        yield return path;
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }
    }
}

internal static class Native
{
    public const uint DIGCF_PRESENT = 0x00000002;
    public const uint DIGCF_DEVICEINTERFACE = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    public struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode,
        byte[]? lpInBuffer, int nInBufferSize, byte[]? lpOutBuffer, int nOutBufferSize,
        out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteFile(SafeFileHandle hFile, byte[] lpBuffer, int nNumberOfBytesToWrite,
        out int lpNumberOfBytesWritten, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ReadFile(SafeFileHandle hFile, byte[] lpBuffer, int nNumberOfBytesToRead,
        out int lpNumberOfBytesRead, IntPtr lpOverlapped);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
        ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData,
        int deviceInterfaceDetailDataSize, out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
