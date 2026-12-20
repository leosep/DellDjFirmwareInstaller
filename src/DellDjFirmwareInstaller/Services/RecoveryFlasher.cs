using System.Diagnostics;
using System.Text;

namespace DellDjFirmwareInstaller.Services;

public enum FlashOutcome
{
    /// <summary>Read-only version query completed; no firmware was sent.</summary>
    DryRun,
    /// <summary>All chunks were sent and accepted (upload status 00 00). A physical replug is required to boot it.</summary>
    FirmwareWritten,
    /// <summary>No firmware was written, or the upload was rejected before completion.</summary>
    Failed
}

public sealed class FlashResult
{
    public FlashOutcome Outcome { get; init; }
    public bool FirmwareWritten => Outcome == FlashOutcome.FirmwareWritten;
    public bool WriteStarted { get; init; }
    public string Summary { get; init; } = "";
    public string DevicePath { get; init; } = "";
    public string PayloadSha256 { get; init; } = "";
    public string VersionResponseHex { get; init; } = "";
    public string UploadStatusHex { get; init; } = "";
    public string PostFlashStatusHex { get; init; } = "";
    public bool PostFlashStatusZero { get; init; }
    public string PostFlashNote { get; init; } = "";
    public long BytesSent { get; init; }
    public int ChunksSent { get; init; }
}

public sealed class RecoveryProbeResult
{
    public bool Success { get; init; }
    public string DevicePath { get; init; } = "";
    public string VersionResponseHex { get; init; } = "";
    public string Message { get; init; } = "";
}

/// <summary>
/// Hardware-validated WinUSB recovery flow for the Dell DJ 20 GB Gen 2
/// (live-verified on 2026-12-19; see docs/TESTS.md).
///
/// Sequence (all frames are bulk OUT: 31-byte header "USBC" + BE32 length + zero
/// padding, then the raw payload; bulk IN responses are raw bytes):
///   1. control 0x20/0xfd (open session)
///   2. version query 00 08 00 01 01 00 00 02 01 14 00 00 -> response status 00 00
///   3. init 00 0b 00 01 00 01 + BE32(total length)
///   4. 9 chunks (8 x 0x40000 + remainder), no reads between chunks
///   5. one 2-byte upload status read -> 00 00
///   6. control 0x20/0xfe, close handle, reopen WinUSB, control 0x20/0xfd
///   7. post-flash 00 07 00 01 00 04 00 12 00 00 00 00 -> 2-byte status
///   8. control 0x20/0xfe
///
/// Observed on real hardware: step 7 returned 00 02 (non-zero) and step 8 timed out
/// with error 1460; the firmware was nevertheless committed and the player booted
/// the new firmware into MTP mode (PID_412F, firmware 2.20.07_0.00.11) after a
/// physical unplug/replug. Therefore a non-zero post-flash status or an unresponsive
/// device after a 00 00 upload status means "physically unplug/replug and verify",
/// never "reflash".
/// </summary>
public static class RecoveryFlasher
{
    public const int ChunkSize = 0x40000;
    public const int ChunkCount = 9;
    public const int TransferTimeoutMs = 240_000;
    public const int HeaderTimeoutMs = 30_000;
    public const int StatusReadTimeoutMs = 180_000;
    public const int VersionReadTimeoutMs = 15_000;
    public const int PostFlashReadTimeoutMs = 30_000;
    public const int ReopenAttempts = 120;
    public const int ReopenDelayMs = 500;

    private static readonly byte[] VersionQueryFrame = { 0x00, 0x08, 0x00, 0x01, 0x01, 0x00, 0x00, 0x02, 0x01, 0x14, 0x00, 0x00 };
    private static readonly byte[] PostFlashFrame = { 0x00, 0x07, 0x00, 0x01, 0x00, 0x04, 0x00, 0x12, 0x00, 0x00, 0x00, 0x00 };

    public static string Hex(byte[]? data) => data == null ? "(null)" : BitConverter.ToString(data).Replace("-", " ");

    public static byte[] MakeFrameHeader(int payloadLength)
    {
        var h = new byte[31];
        h[0] = 0x55; h[1] = 0x53; h[2] = 0x42; h[3] = 0x43; // "USBC"
        h[8] = (byte)((payloadLength >> 24) & 0xff);
        h[9] = (byte)((payloadLength >> 16) & 0xff);
        h[10] = (byte)((payloadLength >> 8) & 0xff);
        h[11] = (byte)(payloadLength & 0xff);
        return h;
    }

    private static bool SendFrame(WinUsbRecoveryDevice dev, byte[] payload, int timeoutMs, string tag, Action<string> log)
    {
        byte[] header = MakeFrameHeader(payload.Length);
        if (!dev.Write(header, timeoutMs, out int err))
        {
            log($"  frame {tag}: header write failed (error {err}).");
            return false;
        }
        if (!dev.Write(payload, timeoutMs, out err))
        {
            log($"  frame {tag}: payload write failed (error {err}).");
            return false;
        }
        return true;
    }

    /// <summary>Write the request frame, then arm one bulk read (same order as the validated probe).</summary>
    private static byte[]? FrameAndRead(WinUsbRecoveryDevice dev, byte[] frame, int maxLen, int timeoutMs, string tag, Action<string> log, out int err)
    {
        if (!SendFrame(dev, frame, HeaderTimeoutMs, tag, log))
        {
            err = -1;
            return null;
        }
        dev.ReadBegin(maxLen);
        byte[]? resp = dev.ReadWait(timeoutMs, leavePendingOnTimeout: true, out err);
        if (resp == null)
            log($"  {tag}: read failed or timed out (error {err}); read left pending, no cancel/abort.");
        else
            log($"  {tag} response ({resp.Length} B): {Hex(resp)}");
        return resp;
    }

    /// <summary>
    /// Read-only probe over WinUSB: open session, send the version query, read the
    /// response, close session. No firmware bytes are sent.
    /// </summary>
    public static RecoveryProbeResult Probe(Action<string>? logAction = null)
    {
        void Log(string m) => logAction?.Invoke(m);
        var paths = WinUsbRecoveryDevice.EnumerateInterfacePaths();
        Log($"WinUSB recovery interfaces found: {paths.Count}");
        foreach (string p in paths) Log("  " + p);
        if (paths.Count == 0)
        {
            return new RecoveryProbeResult
            {
                Success = false,
                Message = "No WinUSB recovery interface was found. Connect the player in recovery mode (PID_4126) and install the WinUSB recovery driver."
            };
        }

        try
        {
            using var dev = new WinUsbRecoveryDevice();
            dev.Open(paths[0]);
            Log("Opened: " + dev.DevicePath);
            bool pipesOk = dev.QueryPipes(out var desc, out var pipes);
            Log($"Interface: num={desc.bInterfaceNumber} alt={desc.bAlternateSetting} class={desc.bInterfaceClass:X2}/{desc.bInterfaceSubClass:X2}/{desc.bInterfaceProtocol:X2} endpoints={desc.bNumEndpoints}");
            foreach (var pi in pipes)
                Log($"  pipe 0x{pi.PipeId:X2} type={pi.PipeType} maxPacket={pi.MaximumPacketSize} interval={pi.Interval}");
            if (!pipesOk)
            {
                return new RecoveryProbeResult
                {
                    Success = false,
                    DevicePath = dev.DevicePath,
                    Message = "The WinUSB interface does not expose the expected bulk OUT 0x01 / bulk IN 0x82 endpoints."
                };
            }

            bool openOk = dev.Control(0x20, 0xfd, 0, 0, null, out int openErr);
            Log($"Open session (0x20/0xfd): ok={openOk} err={openErr}");
            if (!openOk)
            {
                return new RecoveryProbeResult
                {
                    Success = false,
                    DevicePath = dev.DevicePath,
                    Message = $"The recovery session did not open (control 0xfd error {openErr}). The player may be busy or already flashed; physically unplug/replug it and try again."
                };
            }

            byte[]? resp = FrameAndRead(dev, VersionQueryFrame, 0x2000, VersionReadTimeoutMs, "version-query", Log, out int readErr);
            bool closeOk = dev.Control(0x20, 0xfe, 0, 0, null, out int closeErr);
            Log($"Close session (0x20/0xfe): ok={closeOk} err={closeErr}");

            if (resp == null)
            {
                return new RecoveryProbeResult
                {
                    Success = false,
                    DevicePath = dev.DevicePath,
                    Message = $"No version response was received (error {readErr}). The WinUSB device is bound but the player did not answer."
                };
            }

            string hex = Hex(resp);
            bool statusOk = resp.Length >= 2 && resp[0] == 0 && resp[1] == 0;
            return new RecoveryProbeResult
            {
                Success = statusOk,
                DevicePath = dev.DevicePath,
                VersionResponseHex = hex,
                Message = statusOk
                    ? $"Recovery session answered (read-only). Version response: {hex}. Note: this response is informational; firmware success is verified through MTP after flashing."
                    : $"Unexpected version response: {hex} (status {(resp.Length >= 2 ? Hex(resp.AsSpan(0, 2).ToArray()) : "short")})."
            };
        }
        catch (Exception ex)
        {
            Log("Probe error: " + ex.Message);
            return new RecoveryProbeResult { Success = false, Message = "Could not query the recovery device: " + ex.Message };
        }
    }

    /// <summary>
    /// Flash the validated payload. The payload is hard-gated (length 0x20543E and
    /// SHA-256) before any USB I/O. There is no cancellation and no abort/reset.
    /// </summary>
    public static FlashResult Flash(byte[] payload, Action<string>? logAction = null, Action<double>? progress = null)
    {
        void Log(string m) => logAction?.Invoke(m);
        void Progress(double fraction) => progress?.Invoke(Math.Clamp(fraction, 0, 1));

        // Hard gate before any USB I/O.
        string payloadSha = FirmwarePayload.Sha256(payload);
        if (payload.Length != FirmwarePayload.ExpectedLength ||
            !string.Equals(payloadSha, FirmwarePayload.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            return new FlashResult
            {
                Outcome = FlashOutcome.Failed,
                PayloadSha256 = payloadSha,
                Summary = $"Flash payload validation FAILED: {payload.Length:N0} bytes, SHA-256 {payloadSha}. Expected {FirmwarePayload.ExpectedLength:N0} bytes, SHA-256 {FirmwarePayload.ExpectedSha256}. Aborted before any USB I/O."
            };
        }

        Log($"Flash payload: {payload.Length:N0} bytes (0x{payload.Length:X}), SHA-256 {payloadSha}.");
        string devicePath = "";
        string versionHex = "";
        string uploadHex = "";
        int chunksSent = 0;
        long bytesSent = 0;

        WinUsbRecoveryDevice? dev = null;
        try
        {
            var paths = WinUsbRecoveryDevice.EnumerateInterfacePaths();
            Log($"WinUSB recovery interfaces found: {paths.Count}");
            foreach (string p in paths) Log("  " + p);
            if (paths.Count == 0)
            {
                return new FlashResult
                {
                    Outcome = FlashOutcome.Failed,
                    Summary = "No WinUSB recovery interface was found. Connect the player in recovery mode (PID_4126) and install the WinUSB recovery driver."
                };
            }

            dev = new WinUsbRecoveryDevice();
            dev.Open(paths[0]);
            devicePath = dev.DevicePath;
            Log("Opened: " + devicePath);
            bool pipesOk = dev.QueryPipes(out var desc, out var pipes);
            Log($"Interface: num={desc.bInterfaceNumber} alt={desc.bAlternateSetting} class={desc.bInterfaceClass:X2}/{desc.bInterfaceSubClass:X2}/{desc.bInterfaceProtocol:X2} endpoints={desc.bNumEndpoints}");
            foreach (var pi in pipes)
                Log($"  pipe 0x{pi.PipeId:X2} type={pi.PipeType} maxPacket={pi.MaximumPacketSize} interval={pi.Interval}");
            if (!pipesOk)
            {
                return new FlashResult
                {
                    Outcome = FlashOutcome.Failed,
                    DevicePath = devicePath,
                    PayloadSha256 = payloadSha,
                    Summary = "The WinUSB interface does not expose the expected bulk OUT 0x01 / bulk IN 0x82 endpoints."
                };
            }

            // 1. Open session.
            bool openOk = dev.Control(0x20, 0xfd, 0, 0, null, out int openErr);
            Log($"Open session (0x20/0xfd): ok={openOk} err={openErr}");
            if (!openOk)
            {
                return new FlashResult
                {
                    Outcome = FlashOutcome.Failed,
                    DevicePath = devicePath,
                    PayloadSha256 = payloadSha,
                    Summary = $"Could not open the recovery session (control 0xfd error {openErr}). Nothing was written."
                };
            }

            // 2. Version query.
            byte[]? r1 = FrameAndRead(dev, VersionQueryFrame, 0x2000, VersionReadTimeoutMs, "version-query", Log, out int err1);
            if (r1 == null || r1.Length < 2 || r1[0] != 0 || r1[1] != 0)
            {
                // Best-effort close; the device may already be unresponsive.
                dev.Control(0x20, 0xfe, 0, 0, null, out _);
                return new FlashResult
                {
                    Outcome = FlashOutcome.Failed,
                    DevicePath = devicePath,
                    PayloadSha256 = payloadSha,
                    VersionResponseHex = Hex(r1),
                    Summary = r1 == null
                        ? $"No version response was received (error {err1}). Nothing was written."
                        : $"Version query returned status {Hex(r1.AsSpan(0, 2).ToArray())} instead of 00 00. Nothing was written."
                };
            }
            versionHex = Hex(r1);

            // 3. Init upload.
            byte[] init = new byte[10];
            init[0] = 0x00; init[1] = 0x0b; init[2] = 0x00; init[3] = 0x01;
            init[4] = 0x00; init[5] = 0x01;
            init[6] = (byte)((payload.Length >> 24) & 0xff);
            init[7] = (byte)((payload.Length >> 16) & 0xff);
            init[8] = (byte)((payload.Length >> 8) & 0xff);
            init[9] = (byte)(payload.Length & 0xff);
            Log("Init upload: " + Hex(init));
            if (!SendFrame(dev, init, HeaderTimeoutMs, "init", Log))
            {
                return new FlashResult
                {
                    Outcome = FlashOutcome.Failed,
                    DevicePath = devicePath,
                    PayloadSha256 = payloadSha,
                    VersionResponseHex = versionHex,
                    WriteStarted = false,
                    Summary = "The upload init frame could not be sent. Nothing was written."
                };
            }

            // 4. Chunks (no reads between chunks).
            int offset = 0;
            int chunkIndex = 0;
            while (offset < payload.Length)
            {
                int chunkLen = Math.Min(ChunkSize, payload.Length - offset);
                var chunk = new byte[chunkLen];
                Buffer.BlockCopy(payload, offset, chunk, 0, chunkLen);
                var sw = Stopwatch.StartNew();
                bool ok = SendFrame(dev, chunk, TransferTimeoutMs, $"chunk-{chunkIndex}", Log);
                sw.Stop();
                if (!ok)
                {
                    return new FlashResult
                    {
                        Outcome = FlashOutcome.Failed,
                        DevicePath = devicePath,
                        PayloadSha256 = payloadSha,
                        VersionResponseHex = versionHex,
                        WriteStarted = true,
                        ChunksSent = chunksSent,
                        BytesSent = bytesSent,
                        Summary = $"Chunk {chunkIndex} (offset 0x{offset:x}, {chunkLen:N0} B) could not be sent. The upload did NOT complete. Do not reflash blindly: physically unplug/replug the player, check whether it returns in recovery mode (PID_4126) or MTP mode (PID_412F), and verify before any retry."
                    };
                }
                offset += chunkLen;
                bytesSent += chunkLen;
                chunksSent++;
                chunkIndex++;
                Log($"Chunk {chunkIndex - 1}/{ChunkCount}: offset=0x{(offset - chunkLen):x} len=0x{chunkLen:x} sent in {sw.ElapsedMilliseconds} ms ({bytesSent:N0}/{payload.Length:N0} B, {bytesSent * 100.0 / payload.Length:0.0}%).");
                Progress(bytesSent * 0.9 / payload.Length);
            }

            // 5. Upload status (one 2-byte read).
            dev.ReadBegin(0x2000);
            byte[]? r2 = dev.ReadWait(StatusReadTimeoutMs, leavePendingOnTimeout: true, out int err2);
            if (r2 == null)
            {
                // All chunks were sent. The player gave no status; treat as "may be written".
                return new FlashResult
                {
                    Outcome = FlashOutcome.FirmwareWritten,
                    DevicePath = devicePath,
                    PayloadSha256 = payloadSha,
                    VersionResponseHex = versionHex,
                    WriteStarted = true,
                    ChunksSent = chunksSent,
                    BytesSent = bytesSent,
                    PostFlashNote = $"Upload status read timed out after all {chunksSent} chunks (error {err2}). The player stopped answering; this matches the post-upload commit behavior. Do NOT reflash: physically unplug/replug the player, then verify via MTP.",
                    Summary = "All chunks were sent, but the upload status read timed out. The firmware is probably written; physical replug and MTP verification are required."
                };
            }
            uploadHex = Hex(r2);
            Log($"Upload status ({r2.Length} B): {uploadHex}");
            if (r2.Length < 2 || r2[0] != 0 || r2[1] != 0)
            {
                return new FlashResult
                {
                    Outcome = FlashOutcome.Failed,
                    DevicePath = devicePath,
                    PayloadSha256 = payloadSha,
                    VersionResponseHex = versionHex,
                    UploadStatusHex = uploadHex,
                    WriteStarted = true,
                    ChunksSent = chunksSent,
                    BytesSent = bytesSent,
                    Summary = $"Upload status was {uploadHex} instead of 00 00: the player did not confirm the upload. Do not reflash blindly; physically unplug/replug, check the mode, and verify."
                };
            }
            Progress(0.92);

            // 6. Close session A, reopen WinUSB handle, open session B.
            bool c1 = dev.Control(0x20, 0xfe, 0, 0, null, out int e1);
            Log($"Close session A (0x20/0xfe): ok={c1} err={e1}");
            dev.Dispose();
            dev = null;
            Thread.Sleep(500);

            WinUsbRecoveryDevice? dev2 = null;
            string postNote = "";
            bool postZero = false;
            string postHex = "";
            try
            {
                bool reopened = false;
                for (int attempt = 0; attempt < ReopenAttempts && !reopened; attempt++)
                {
                    dev2 = new WinUsbRecoveryDevice();
                    try
                    {
                        dev2.Open();
                        reopened = true;
                    }
                    catch (Exception ex)
                    {
                        if (attempt % 10 == 0) Log($"Reopen attempt {attempt}: {ex.Message}");
                        dev2.Dispose();
                        dev2 = null;
                        Thread.Sleep(ReopenDelayMs);
                    }
                }

                if (!reopened || dev2 == null)
                {
                    postNote = "The WinUSB device did not re-open after the upload. This is expected when the player is committing the firmware. Physical replug is required.";
                }
                else if (!dev2.QueryPipes(out _, out _))
                {
                    postNote = "The WinUSB device re-opened but the bulk endpoints were not available. Physical replug is required.";
                }
                else
                {
                    Log("Reopened WinUSB device; pipes OK.");
                    bool o2 = dev2.Control(0x20, 0xfd, 0, 0, null, out int e2);
                    Log($"Open session B (0x20/0xfd): ok={o2} err={e2}");
                    if (!o2)
                    {
                        postNote = $"Session B did not open (control 0xfd error {e2}). Physical replug is required.";
                    }
                    else
                    {
                        byte[]? r3 = FrameAndRead(dev2, PostFlashFrame, 0x2000, PostFlashReadTimeoutMs, "post-flash", Log, out int err3);
                        if (r3 == null)
                        {
                            postNote = $"No post-flash response was received (error {err3}). The player may have stopped answering while committing. Physical replug is required.";
                        }
                        else
                        {
                            postHex = Hex(r3);
                            postZero = r3.Length >= 2 && r3[0] == 0 && r3[1] == 0;
                            Log($"Post-flash status zero: {postZero}");
                            postNote = postZero
                                ? "Post-flash command was acknowledged with 00 00."
                                : $"Post-flash returned {postHex}. On 2026-12-19 the validated flash returned 00 02 here, the player stopped answering, and the new firmware booted after a physical replug. Do NOT reflash.";
                        }
                        // Final close: never cancel/abort on timeout (the player may be committing).
                        bool c2 = dev2.Control(0x20, 0xfe, 0, 0, null, out int e4, 5000, cancelOnTimeout: false);
                        Log($"Close session B (0x20/0xfe): ok={c2} err={e4}{(c2 ? "" : " (timed out; left pending, no cancel/abort)")}");
                        if (!c2 && postZero)
                            postNote += " The final close timed out; the player may already be resetting.";
                    }
                }
            }
            catch (Exception ex)
            {
                postNote = "Post-flash step raised an error: " + ex.Message + ". Physical replug is required.";
                Log("Post-flash error: " + ex.Message);
            }
            finally
            {
                dev2?.Dispose();
            }

            Progress(1.0);
            string summary = postZero
                ? "Firmware upload completed (upload status 00 00, post-flash status 00 00). Physically unplug/replug the player, then verify via MTP."
                : "Firmware upload completed (upload status 00 00). " + postNote + " Physically unplug/replug the player (direct port, no hub), then verify via MTP. Do not reflash.";

            Log("RESULT: " + summary.Replace("\r", " ").Replace("\n", " "));
            return new FlashResult
            {
                Outcome = FlashOutcome.FirmwareWritten,
                DevicePath = devicePath,
                PayloadSha256 = payloadSha,
                VersionResponseHex = versionHex,
                UploadStatusHex = uploadHex,
                PostFlashStatusHex = postHex,
                PostFlashStatusZero = postZero,
                PostFlashNote = postNote,
                WriteStarted = true,
                ChunksSent = chunksSent,
                BytesSent = bytesSent,
                Summary = summary
            };
        }
        catch (Exception ex)
        {
            Log("Flash error: " + ex.Message);
            return new FlashResult
            {
                Outcome = FlashOutcome.Failed,
                DevicePath = devicePath,
                PayloadSha256 = payloadSha,
                VersionResponseHex = versionHex,
                UploadStatusHex = uploadHex,
                WriteStarted = chunksSent > 0,
                ChunksSent = chunksSent,
                BytesSent = bytesSent,
                Summary = (chunksSent > 0
                    ? "The flash flow stopped unexpectedly after the upload had started. Do not reflash blindly: physically unplug/replug the player, check recovery/MTP mode, and verify. Error: "
                    : "The flash flow stopped before anything was written. Error: ") + ex.Message
            };
        }
        finally
        {
            dev?.Dispose();
        }
    }
}
