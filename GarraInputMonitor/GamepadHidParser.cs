using System.Buffers.Binary;

namespace GarraInputMonitor;

/// <summary>
/// Converte o relatório HID bruto (buffer do ReadFile) em <see cref="XInput.XINPUT_GAMEPAD"/> para o painel direito.
/// A documentação genérica não correspondeu ao teu hardware — o mapeamento é <b>manual</b>, botão a botão.
/// Edita só a região em <see cref="GamepadHidManualMap.TryBuild"/>.
/// </summary>
internal static class GamepadHidParser
{
    public static bool TryParseGamepadReport(ReadOnlySpan<byte> data, out XInput.XINPUT_GAMEPAD gp, out HidPanelExtras hidExtras)
        => GamepadHidManualMap.TryBuild(data, out gp, out hidExtras);
}

/// <summary>
/// Mapeamento explícito: para cada controlo indica-se o índice do byte no relatório (0 = primeiro byte)
/// e a máscara em hexadecimal (ex.: <c>0x01</c>, <c>0x80</c>). Usa <c>-1</c> no índice para “ainda não definido”.
/// </summary>
internal static class GamepadHidManualMap
{
    /// <summary>Stick esquerdo X/Y (0–255 → int16), byte 1 e 2 → índices 1 e 2.</summary>
    private const int StickLeftXByteIndex = 1;
    private const int StickLeftYByteIndex = 2;

    /// <summary>Stick direito X/Y — índices 3 e 4.</summary>
    private const int StickRightXByteIndex = 3;
    private const int StickRightYByteIndex = 4;

    /// <summary>ABXY (nibble alto) — só este byte.</summary>
    private const int AbxyByteIndex = 5;

    /// <summary>D-pad (nibble baixo): índice 5 — evita “CIMA” falso quando [6] vinha a 00.</summary>
    private const int DpadReportByteIndex = 5;

    /// <summary>LB/RB, Back/Start, LS/RS, LT/RT digitais (0x04 / 0x08) — índice 6.</summary>
    private const int MiscButtonsByteIndex = 6;

    /// <summary>Macro L (0x10) e Macro R (0x08) — byte 7 → índice 7.</summary>
    private const int MacroByteIndex = 7;

    /// <summary>LT analógico 0–255 — byte 8 → índice 8.</summary>
    private const int AnalogLtByteIndex = 8;

    /// <summary>RT analógico 0–255 — byte 9 → índice 9.</summary>
    private const int AnalogRtByteIndex = 9;

    /// <summary>Mínimo de bytes para tentar mapear (índices altos só se <c>Length</c> permitir).</summary>
    public const int MinReportBytes = 6;

    public static bool TryBuild(ReadOnlySpan<byte> raw, out XInput.XINPUT_GAMEPAD gp, out HidPanelExtras hidExtras)
    {
        gp = default;
        hidExtras = default;
        if (raw.Length < MinReportBytes)
            return false;

        ushort w = 0;
        byte lt = 0, rt = 0;
        short lx = 0, ly = 0, rx = 0, ry = 0;
        var macroL = false;
        var macroR = false;
        var ltDigital = false;
        var rtDigital = false;

        if (raw.Length > StickRightYByteIndex)
        {
            lx = StickAxis8(raw[StickLeftXByteIndex]);
            ly = (short)-StickAxis8(raw[StickLeftYByteIndex]);
            rx = StickAxis8(raw[StickRightXByteIndex]);
            ry = (short)-StickAxis8(raw[StickRightYByteIndex]);
        }

        // ─── ABXY: só no byte índice 5 (máscaras no nibble alto). ─
        OrAbxyByte(raw, ref w);

        if (raw.Length > DpadReportByteIndex)
            OrDpadLowNibble(raw, DpadReportByteIndex, ref w);

        if (raw.Length > MiscButtonsByteIndex)
        {
            var b6 = raw[MiscButtonsByteIndex];
            ltDigital = (b6 & 0x04) != 0;
            rtDigital = (b6 & 0x08) != 0;
            OrLbRbMenuThumbByte(raw, MiscButtonsByteIndex, ref w);
        }

        if (raw.Length > MacroByteIndex)
            OrMacroFromByte(raw, MacroByteIndex, out macroL, out macroR);

        // Gatilho analógico só nos bytes 8/9 — não misturar com 0x04/0x08 (digital), senão Max ficava em FF e a barra ia sempre ao fundo.
        if (raw.Length > AnalogLtByteIndex)
            lt = raw[AnalogLtByteIndex];
        if (raw.Length > AnalogRtByteIndex)
            rt = raw[AnalogRtByteIndex];

        gp.wButtons = w;
        gp.bLeftTrigger = lt;
        gp.bRightTrigger = rt;
        gp.sThumbLX = lx;
        gp.sThumbLY = ly;
        gp.sThumbRX = rx;
        gp.sThumbRY = ry;

        hidExtras = new HidPanelExtras(macroL, macroR, ltDigital, rtDigital);
        return true;
    }

    /// <summary>
    /// Nibble baixo: repouso=0x0F; cardinais 00/02/04/06; diagonais 01/03/05/07 (dois braços no XInput).
    /// </summary>
    private static void OrDpadLowNibble(ReadOnlySpan<byte> raw, int byteIndex, ref ushort w)
    {
        if ((uint)byteIndex >= (uint)raw.Length)
            return;

        const ushort U = XInput.GAMEPAD_DPAD_UP;
        const ushort R = XInput.GAMEPAD_DPAD_RIGHT;
        const ushort D = XInput.GAMEPAD_DPAD_DOWN;
        const ushort L = XInput.GAMEPAD_DPAD_LEFT;

        switch (raw[byteIndex] & 0x0F)
        {
            case 0x0F:
                break;
            case 0x00:
                w |= U;
                break;
            case 0x01:
                w |= U | R;
                break;
            case 0x02:
                w |= R;
                break;
            case 0x03:
                w |= R | D;
                break;
            case 0x04:
                w |= D;
                break;
            case 0x05:
                w |= D | L;
                break;
            case 0x06:
                w |= L;
                break;
            case 0x07:
                w |= L | U;
                break;
        }
    }

    /// <summary>LB/RB, Back/Start, LS/RS (bits 0x04/0x08 são só digitais — ver <see cref="HidPanelExtras"/>).</summary>
    private static void OrLbRbMenuThumbByte(ReadOnlySpan<byte> raw, int byteIndex, ref ushort w)
    {
        if ((uint)byteIndex >= (uint)raw.Length)
            return;

        var b = raw[byteIndex];
        if ((b & 0x01) != 0)
            w |= XInput.GAMEPAD_LEFT_SHOULDER;
        if ((b & 0x02) != 0)
            w |= XInput.GAMEPAD_RIGHT_SHOULDER;
        if ((b & 0x10) != 0)
            w |= XInput.GAMEPAD_BACK;
        if ((b & 0x20) != 0)
            w |= XInput.GAMEPAD_START;
        if ((b & 0x40) != 0)
            w |= XInput.GAMEPAD_LEFT_THUMB;
        if ((b & 0x80) != 0)
            w |= XInput.GAMEPAD_RIGHT_THUMB;
    }

    private static void OrMacroFromByte(ReadOnlySpan<byte> raw, int byteIndex, out bool macroL, out bool macroR)
    {
        macroL = false;
        macroR = false;
        if ((uint)byteIndex >= (uint)raw.Length)
            return;

        var b = raw[byteIndex];
        macroR = (b & 0x08) != 0;
        macroL = (b & 0x10) != 0;
    }

    /// <summary>ABXY a partir do byte no índice <see cref="AbxyByteIndex"/> (A=0x20, B=0x40, X=0x10, Y=0x80).</summary>
    private static void OrAbxyByte(ReadOnlySpan<byte> raw, ref ushort w)
    {
        if (Bit(raw, AbxyByteIndex, 0x20))
            w |= XInput.GAMEPAD_A;
        if (Bit(raw, AbxyByteIndex, 0x40))
            w |= XInput.GAMEPAD_B;
        if (Bit(raw, AbxyByteIndex, 0x10))
            w |= XInput.GAMEPAD_X;
        if (Bit(raw, AbxyByteIndex, 0x80))
            w |= XInput.GAMEPAD_Y;
    }

    /// <summary>Byte 0–255 com repouso ~128 → eixo XInput (~−32768…32767).</summary>
    private static short StickAxis8(byte u)
    {
        var v = (int)(u - 128) * 256;
        if (v > short.MaxValue)
            return short.MaxValue;
        if (v < short.MinValue)
            return short.MinValue;
        return (short)v;
    }

    /// <summary>Testa um bit num byte do relatório.</summary>
    internal static bool Bit(ReadOnlySpan<byte> r, int byteIndex, byte mask)
    {
        if ((uint)byteIndex >= (uint)r.Length)
            return false;
        return (r[byteIndex] & mask) != 0;
    }

    internal static byte ByteAt(ReadOnlySpan<byte> r, int byteIndex)
    {
        if (byteIndex < 0 || byteIndex >= r.Length)
            return 0;
        return r[byteIndex];
    }

    internal static short Int16Le(ReadOnlySpan<byte> r, int firstByteIndex)
    {
        if (firstByteIndex < 0 || firstByteIndex + 2 > r.Length)
            return 0;
        return BinaryPrimitives.ReadInt16LittleEndian(r.Slice(firstByteIndex, 2));
    }
}
