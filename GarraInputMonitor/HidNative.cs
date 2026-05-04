using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace GarraInputMonitor;

/// <summary>Usage Page «Generic Desktop» (HID).</summary>
internal static class HidUsagePages
{
    public const ushort GenericDesktop = 0x01;
}

/// <summary>Usages de topo «Generic Desktop» relevantes para comando tipo gamepad.</summary>
internal static class HidGenericDesktopUsage
{
    public const ushort Joystick = 0x04;
    public const ushort GamePad = 0x05;
    public const ushort MultiAxisController = 0x08;
}

internal static class HidNative
{
    public const ushort MsiVendorId = 0x0DB0;

    private static readonly Guid HidGuid = new("4D1E55B2-F16F-11CF-88CB-001111000030");
    private static readonly Regex VidRegex = new(@"vid_([0-9a-fA-F]{4})", RegexOptions.Compiled);
    private static readonly Regex PidRegex = new(@"pid_([0-9a-fA-F]{4})", RegexOptions.Compiled);

    private const uint DigcfPresent = 0x02;
    private const uint DigcfDeviceinterface = 0x10;

    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;

    public const uint ErrorSharingViolation = 32;
    public const uint ErrorAccessDenied = 5;

    public sealed record HidPathInfo(string Path, ushort? VidFromPath, ushort? PidFromPath);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(
        IntPtr hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nuint Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr devInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [StructLayout(LayoutKind.Sequential)]
    public struct HiddAttributes
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HiddAttributes attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern uint HidP_GetCaps(IntPtr preparsedData, IntPtr caps);

    private const uint HidpStatusSuccess = 0x00110000;

    public static List<HidPathInfo> EnumerateHidPaths()
    {
        var list = new List<HidPathInfo>();
        var guid = HidGuid;
        IntPtr devs = SetupDiGetClassDevsW(ref guid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceinterface);
        if (devs == new IntPtr(-1))
            return list;

        try
        {
            var ifData = new SpDeviceInterfaceData { cbSize = Marshal.SizeOf<SpDeviceInterfaceData>() };
            for (uint i = 0;; i++)
            {
                if (!SetupDiEnumDeviceInterfaces(devs, IntPtr.Zero, ref guid, i, ref ifData))
                    break;

                uint need = 0;
                _ = SetupDiGetDeviceInterfaceDetailW(devs, ref ifData, IntPtr.Zero, 0, out need, IntPtr.Zero);
                if (need < 8)
                    continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)need);
                try
                {
                    WriteCbSizeForDetail(detailBuf);
                    if (!SetupDiGetDeviceInterfaceDetailW(devs, ref ifData, detailBuf, need, out _, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4)) ?? string.Empty;
                    if (path.Length == 0)
                        continue;

                    ParseVidPid(path, out ushort? vid, out ushort? pid);
                    list.Add(new HidPathInfo(path, vid, pid));
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devs);
        }

        return list;
    }

    /// <summary>
    /// Apenas caminhos HID cujo relatório de topo é Joystick / Game Pad / Multi-axis (evita abrir teclados, ratos, headsets, etc.).
    /// Se o uso HID não coincidir (drivers raros), inclui dispositivos MSI Claw / vendor conhecido pelo VID do caminho.
    /// </summary>
    public static List<HidPathInfo> EnumerateGamepadHidPaths()
    {
        const int peekTimeoutMs = 250;
        const long budgetMs = 8000;
        const int maxProbes = 96;

        var all = EnumerateHidPaths();
        var result = new List<HidPathInfo>();

        // VID conhecido primeiro: se o tempo total esgotar, tende a ter já o comando certo.
        var ordered = all
            .OrderByDescending(info => info.VidFromPath == MsiVendorId)
            .ThenBy(info => info.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        long deadline = Environment.TickCount64 + budgetMs;
        int probes = 0;

        foreach (var info in ordered)
        {
            if (Environment.TickCount64 > deadline || probes >= maxProbes)
                break;
            probes++;

            if (!TryPeekGamepadLikeWithTimeout(info.Path, peekTimeoutMs, out var usagePage, out var usage))
                continue;
            if (usagePage != HidUsagePages.GenericDesktop)
                continue;
            if (usage != HidGenericDesktopUsage.Joystick
                && usage != HidGenericDesktopUsage.GamePad
                && usage != HidGenericDesktopUsage.MultiAxisController)
                continue;
            result.Add(info);
        }

        if (result.Count > 0)
            return result;

        foreach (var info in all)
        {
            if (info.VidFromPath == MsiVendorId)
                result.Add(info);
        }

        return result;
    }

    /// <summary>
    /// Mesmo que <see cref="TryPeekGamepadLike"/>, mas abandona após <paramref name="timeoutMs"/> para um único dispositivo
    /// não bloquear a enumeração inteira (alguns drivers bloqueiam em CreateFile / GetPreparsedData).
    /// </summary>
    private static bool TryPeekGamepadLikeWithTimeout(string path, int timeoutMs, out ushort usagePage, out ushort usage)
    {
        usagePage = 0;
        usage = 0;

        var t = Task.Run(() =>
        {
            try
            {
                if (!TryPeekGamepadLike(path, out var up, out var u))
                    return (Ok: false, Up: (ushort)0, U: (ushort)0);
                return (Ok: true, Up: up, U: u);
            }
            catch
            {
                return (Ok: false, Up: (ushort)0, U: (ushort)0);
            }
        });

        int ms = Math.Max(1, timeoutMs);
        if (Task.WaitAny(t, Task.Delay(ms)) != 0)
            return false;

        try
        {
            var r = t.Result;
            if (!r.Ok)
                return false;
            usagePage = r.Up;
            usage = r.U;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Abre em modo temporário, lê Usage/UsagePage do topo (HIDP_CAPS) e fecha.</summary>
    private static bool TryPeekGamepadLike(string path, out ushort usagePage, out ushort usage)
    {
        usagePage = 0;
        usage = 0;
        if (!TryOpenRead(path, out var h, out _))
            return false;

        IntPtr preparsed = IntPtr.Zero;
        try
        {
            if (!HidD_GetPreparsedData(h, out preparsed) || preparsed == IntPtr.Zero)
                return false;

            var buf = new byte[512];
            var gch = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                if (HidP_GetCaps(preparsed, gch.AddrOfPinnedObject()) != HidpStatusSuccess)
                    return false;

                usage = BitConverter.ToUInt16(buf, 0);
                usagePage = BitConverter.ToUInt16(buf, 2);
                return true;
            }
            finally
            {
                gch.Free();
            }
        }
        finally
        {
            if (preparsed != IntPtr.Zero)
                HidD_FreePreparsedData(preparsed);
            Close(h);
        }
    }

    private static void WriteCbSizeForDetail(IntPtr detailBuf)
    {
        if (IntPtr.Size == 8)
            Marshal.WriteInt32(detailBuf, 8);
        else
            Marshal.WriteInt32(detailBuf, 5 + IntPtr.Size);
    }

    internal static void ParseVidPid(string path, out ushort? vid, out ushort? pid)
    {
        vid = null;
        pid = null;
        var vm = VidRegex.Match(path);
        var pm = PidRegex.Match(path);
        if (vm.Success && ushort.TryParse(vm.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out var v))
            vid = v;
        if (pm.Success && ushort.TryParse(pm.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out var p))
            pid = p;
    }

    public static bool TryOpenRead(string path, out IntPtr handle, out uint lastError)
    {
        handle = CreateFileW(
            path,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            0,
            OpenExisting,
            0,
            0);

        if (IsInvalid(handle))
        {
            handle = CreateFileW(
                path,
                GenericRead,
                FileShareRead | FileShareWrite,
                0,
                OpenExisting,
                0,
                0);
        }

        lastError = 0;
        if (IsInvalid(handle))
        {
            lastError = (uint)Marshal.GetLastWin32Error();
            handle = IntPtr.Zero;
            return false;
        }

        return true;
    }

    private static bool IsInvalid(IntPtr handle) => handle == IntPtr.Zero || handle == new IntPtr(-1);

    public static void Close(IntPtr handle)
    {
        if (!IsInvalid(handle))
            CloseHandle(handle);
    }

    public static void CancelIo(IntPtr handle)
    {
        if (!IsInvalid(handle))
            CancelIoEx(handle, IntPtr.Zero);
    }

    public static bool TryGetAttributes(IntPtr handle, out HiddAttributes attr)
    {
        attr = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
        return HidD_GetAttributes(handle, ref attr);
    }

    /// <summary>
    /// Obtém dados preparsed e o tamanho do relatório de entrada. Libere com <see cref="FreePreparsed"/> se retornar true.
    /// </summary>
    public static bool TryGetPreparsedAndInputLength(IntPtr handle, out IntPtr preparsed, out int inputLen)
    {
        preparsed = IntPtr.Zero;
        inputLen = 64;

        if (!HidD_GetPreparsedData(handle, out preparsed) || preparsed == IntPtr.Zero)
            return false;

        var buf = new byte[512];
        var gch = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            uint st = HidP_GetCaps(preparsed, gch.AddrOfPinnedObject());
            if (st != HidpStatusSuccess)
            {
                HidD_FreePreparsedData(preparsed);
                preparsed = IntPtr.Zero;
                return false;
            }

            inputLen = BitConverter.ToUInt16(buf, 4);
            if (inputLen <= 0)
                inputLen = 64;
            return true;
        }
        finally
        {
            gch.Free();
        }
    }

    public static void FreePreparsed(IntPtr preparsed)
    {
        if (preparsed != IntPtr.Zero)
            HidD_FreePreparsedData(preparsed);
    }

    public static bool TryReadReport(IntPtr handle, byte[] buffer, out uint read)
    {
        return ReadFile(handle, buffer, (uint)buffer.Length, out read, IntPtr.Zero);
    }
}
