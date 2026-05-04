using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace GarraInputMonitor;

/// <summary>
/// Lê relatórios de entrada HID em thread dedicada (nível driver em modo usuário).
/// </summary>
internal sealed class HidReportSession : IDisposable
{
    private static int _accessDeniedHintLogged;
    private readonly Action<string> _log;
    private readonly Action<XInput.XINPUT_GAMEPAD, HidPanelExtras>? _onGamepad;
    /// <summary>Nome curto ex.: <c>0DB0:1901·2</c> (PID + interface do caminho).</summary>
    private string _shortTag = "";
    private IntPtr _handle;
    private IntPtr _preparsed;
    private Thread? _thread;
    private volatile bool _run;

    public HidReportSession(Action<string> log, Action<XInput.XINPUT_GAMEPAD, HidPanelExtras>? onGamepad = null)
    {
        _log = log;
        _onGamepad = onGamepad;
    }

    public bool Started { get; private set; }

    public bool TryStart(string path)
    {
        if (!HidNative.TryOpenRead(path, out var h, out var err))
        {
            _log($"HID CreateFile 0x{err:X} — {CompactTagFromPath(path)}");
            if (err == HidNative.ErrorSharingViolation || err == HidNative.ErrorAccessDenied)
            {
                if (Interlocked.Increment(ref _accessDeniedHintLogged) == 1)
                    _log("→ Feche MSI Center / joy.cpl / Steam Input se reservarem o HID.");
                else if (_accessDeniedHintLogged == 2)
                    _log("→ (Dica acima aplica-se a todos — suprimindo repetição para outros dispositivos.)");
            }

            return false;
        }

        _handle = h;

        if (!HidNative.TryGetAttributes(_handle, out var attr))
        {
            _log($"HID HidD_GetAttributes falhou — {CompactTagFromPath(path)}");
            HidNative.Close(_handle);
            _handle = IntPtr.Zero;
            return false;
        }

        _shortTag = CompactTag(attr.VendorID, attr.ProductID, path);

        if (!HidNative.TryGetPreparsedAndInputLength(_handle, out _preparsed, out var len))
        {
            _log($"HID HidP_GetCaps falhou; buf 64 — {_shortTag}");
            len = 64;
        }

        var bufferLen = Math.Clamp(len, 16, 4096);
        _run = true;
        _thread = new Thread(() => ReadLoop(bufferLen)) { IsBackground = true, Name = "HID read" };
        _thread.Start();
        Started = true;
        return true;
    }

    private static readonly Regex MiRegex = new(@"[\\&]mi_([0-9a-fA-F]+)", RegexOptions.Compiled);
    private static readonly Regex ColRegex = new(@"[\\&]col([0-9a-fA-F]+)", RegexOptions.Compiled);

    /// <summary>Vid/pid do caminho antes de abrir o handle.</summary>
    private static string CompactTagFromPath(string path)
    {
        HidNative.ParseVidPid(path, out var vid, out var pid);
        if (vid is null || pid is null)
            return path.Length > 48 ? "…" + path[^44..] : path;
        return CompactTag(vid.Value, pid.Value, path);
    }

    private static string CompactTag(ushort vid, ushort pid, string path)
    {
        var baseTag = $"{vid:X4}:{pid:X4}";
        var mi = MiRegex.Match(path);
        if (mi.Success)
            return $"{baseTag}·{mi.Groups[1].Value}";
        var col = ColRegex.Match(path);
        if (col.Success)
            return $"{baseTag}·c{col.Groups[1].Value}";
        return baseTag;
    }

    private const int MaxHexBytes = 20;

    /// <summary>Primeiros <see cref="MaxHexBytes"/> bytes em hex com espaço entre cada byte.</summary>
    private static string FormatReportHex(ReadOnlySpan<byte> data)
    {
        var n = Math.Min(data.Length, MaxHexBytes);
        if (n == 0)
            return "";

        var parts = new string[n];
        for (var i = 0; i < n; i++)
            parts[i] = data[i].ToString("X2");

        var s = string.Join(' ', parts);
        if (data.Length > MaxHexBytes)
            s += $" … (+{data.Length - MaxHexBytes})";

        return s;
    }

    private void ReadLoop(int bufferLen)
    {
        var buf = new byte[bufferLen];
        var prev = new byte[bufferLen];
        var havePrev = false;

        while (_run && !IsInvalid(_handle))
        {
            if (!HidNative.TryReadReport(_handle, buf, out var n))
            {
                if (!_run)
                    break;
                var err = Marshal.GetLastWin32Error();
                if (err == 0)
                    continue;
                _log($"HID ReadFile {err} — {_shortTag}");
                Thread.Sleep(100);
                continue;
            }

            if (n == 0)
                continue;

            var slice = (int)n;
            var span = buf.AsSpan(0, slice);

            if (_onGamepad != null && GamepadHidParser.TryParseGamepadReport(span, out var gp, out var hidExtras))
                _onGamepad(gp, hidExtras);

            if (!havePrev || !prev.AsSpan(0, slice).SequenceEqual(span))
            {
                havePrev = true;
                Array.Copy(buf, prev, slice);
                var hex = FormatReportHex(span);
                _log($"{_shortTag} | {hex}");
            }
        }
    }

    private static bool IsInvalid(IntPtr h) => h == IntPtr.Zero || h == new IntPtr(-1);

    public void Dispose()
    {
        _run = false;
        if (!IsInvalid(_handle))
        {
            HidNative.CancelIo(_handle);
            HidNative.Close(_handle);
            _handle = IntPtr.Zero;
        }

        _thread?.Join(800);
        HidNative.FreePreparsed(_preparsed);
        _preparsed = IntPtr.Zero;
    }
}
