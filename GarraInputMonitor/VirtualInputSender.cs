using System.Runtime.InteropServices;

namespace GarraInputMonitor;

/// <summary>Códigos em <see cref="StoredFunction.VirtualKeys"/>: 0–255 = VK teclado; 0x10000|máscara = pulso de botões XInput no pad virtual.</summary>
internal static class MacroVirtualCodes
{
    public const int PadPulseTag = 0x10000;

    public static int PadPulse(ushort xinputButtonMask) => PadPulseTag | xinputButtonMask;

    public static bool IsPadPulse(int code) =>
        code >= PadPulseTag && code <= PadPulseTag + 0xFFFF;
}

/// <summary>Teclas virtuais + pulsos no Xbox 360 virtual (ViGEm).</summary>
internal static class VirtualInputSender
{
    private const uint KeyeventfKeyup = 0x0002;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);

    /// <summary>Executa a sequência: segmentos consecutivos de VK formam um acorde; entradas 0x10000|mask geram um pulso no pad.</summary>
    public static void PlayMacroSteps(IReadOnlyList<int> steps, Action<string>? log)
    {
        if (steps.Count == 0)
            return;

        var kb = new List<ushort>();
        void FlushKb()
        {
            if (kb.Count == 0)
                return;
            PlayKeyboardChord(kb);
            kb.Clear();
        }

        foreach (var s in steps)
        {
            if (MacroVirtualCodes.IsPadPulse(s))
            {
                FlushKb();
                var mask = (ushort)(s & 0xFFFF);
                if (mask != 0)
                    ViGEmVirtualXbox360.Instance.PulseButtons(mask, log);
            }
            else if (s is >= 0 and <= 255)
            {
                kb.Add((ushort)s);
            }
        }

        FlushKb();
    }

    /// <summary>Apenas teclas de teclado; passos de pad são ignorados (mantidos pelo espelho ViGEm enquanto o gatilho está premido).</summary>
    public static void PlayMacroStepsKeyboardOnly(IReadOnlyList<int> steps, Action<string>? log)
    {
        var filtered = new List<int>();
        foreach (var s in steps)
        {
            if (!MacroVirtualCodes.IsPadPulse(s))
                filtered.Add(s);
        }

        PlayMacroSteps(filtered, log);
    }

    private static void PlayKeyboardChord(IReadOnlyList<ushort> virtualKeys)
    {
        if (virtualKeys.Count == 0)
            return;

        foreach (var vk in virtualKeys)
            keybd_event((byte)Math.Clamp((int)vk, 0, 255), 0, 0, 0);
        for (var i = virtualKeys.Count - 1; i >= 0; i--)
        {
            var vk = (byte)Math.Clamp((int)virtualKeys[i], 0, 255);
            keybd_event(vk, 0, KeyeventfKeyup, 0);
        }
    }
}
