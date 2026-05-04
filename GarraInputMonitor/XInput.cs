using System.Linq;
using System.Runtime.InteropServices;

namespace GarraInputMonitor;

public static class XInput
{
    public const uint ErrorSuccess = 0;
    public const uint ErrorDeviceNotConnected = 0x0000048F;

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    public static extern uint XInputGetState(uint dwUserIndex, ref XINPUT_STATE pState);

    /// <summary>
    /// Primeiro comando XInput ligado, opcionalmente ignorando um índice (ex.: pad ViGEm).
    /// Quando <paramref name="preferSlots123Before0"/> e o skip são desconhecidos, percorre 1→2→3→0 para não ler o slot 0
    /// (o ViGEm costuma ser jogador 1 / índice 0) antes do comando físico.
    /// Com skip definido, usa a ordem 0→3 e ignora só o índice virtual.
    /// Se nada restar com skip, tenta de novo sem ignorar (fallback quando só existe o virtual).
    /// </summary>
    public static bool TryGetFirstGamepad(uint? skipUserIndex, bool preferSlots123Before0, out XINPUT_GAMEPAD gp)
    {
        var order = PickSlotOrder(skipUserIndex, preferSlots123Before0);
        if (TryGetFirstGamepadStrict(skipUserIndex, order, out gp))
            return true;
        if (skipUserIndex.HasValue)
            return TryGetFirstGamepadStrict(null, order, out gp);
        return false;
    }

    private static uint[] PickSlotOrder(uint? skipUserIndex, bool preferSlots123Before0)
    {
        if (skipUserIndex.HasValue || !preferSlots123Before0)
            return new uint[] { 0, 1, 2, 3 };
        return new uint[] { 1, 2, 3, 0 };
    }

    private static bool TryGetFirstGamepadStrict(uint? skipUserIndex, uint[] userIndexOrder, out XINPUT_GAMEPAD gp)
    {
        for (var n = 0; n < userIndexOrder.Length; n++)
        {
            var i = userIndexOrder[n];
            if (skipUserIndex.HasValue && i == skipUserIndex.Value)
                continue;
            var st = new XINPUT_STATE();
            if (XInputGetState(i, ref st) == ErrorSuccess)
            {
                gp = st.Gamepad;
                return true;
            }
        }

        gp = default;
        return false;
    }

    /// <summary>
    /// Com vários XInput ligados, evita devolver o pad ViGEm: prioriza o comando em que <c>(wButtons &amp; espelho) != espelho</c>
    /// (físico já largou) e, em empate, o com menos bits premidos.
    /// </summary>
    public static bool TryGetPhysicalGamepadDisambiguated(
        uint? skipUserIndex,
        bool preferSlots123Before0,
        ushort vigemMirrorHoldBits,
        out XINPUT_GAMEPAD gp)
    {
        uint[] order = PickSlotOrder(skipUserIndex, preferSlots123Before0);
        var list = new List<XINPUT_GAMEPAD>(4);
        void Collect(uint? sk, uint[] ord)
        {
            for (var n = 0; n < ord.Length; n++)
            {
                var i = ord[n];
                if (sk.HasValue && i == sk.Value)
                    continue;
                var st = new XINPUT_STATE();
                if (XInputGetState(i, ref st) == ErrorSuccess)
                    list.Add(st.Gamepad);
            }
        }

        Collect(skipUserIndex, order);
        if (list.Count == 0 && skipUserIndex.HasValue)
        {
            list.Clear();
            Collect(null, order);
        }

        if (list.Count == 0)
        {
            gp = default;
            return false;
        }

        if (list.Count == 1)
        {
            gp = list[0];
            return true;
        }

        if (vigemMirrorHoldBits != 0)
        {
            foreach (var g in list)
            {
                if ((g.wButtons & vigemMirrorHoldBits) != vigemMirrorHoldBits)
                {
                    gp = g;
                    return true;
                }
            }
        }

        gp = list.OrderBy(x => PopCount(x.wButtons)).First();
        return true;
    }

    private static int PopCount(ushort v)
    {
        var n = 0;
        var x = (uint)v;
        while (x != 0)
        {
            n++;
            x &= x - 1;
        }

        return n;
    }

    public const ushort GAMEPAD_DPAD_UP = 0x0001;
    public const ushort GAMEPAD_DPAD_DOWN = 0x0002;
    public const ushort GAMEPAD_DPAD_LEFT = 0x0004;
    public const ushort GAMEPAD_DPAD_RIGHT = 0x0008;
    public const ushort GAMEPAD_START = 0x0010;
    public const ushort GAMEPAD_BACK = 0x0020;
    public const ushort GAMEPAD_LEFT_THUMB = 0x0040;
    public const ushort GAMEPAD_RIGHT_THUMB = 0x0080;
    public const ushort GAMEPAD_LEFT_SHOULDER = 0x0100;
    public const ushort GAMEPAD_RIGHT_SHOULDER = 0x0200;
    public const ushort GAMEPAD_A = 0x1000;
    public const ushort GAMEPAD_B = 0x2000;
    public const ushort GAMEPAD_X = 0x4000;
    public const ushort GAMEPAD_Y = 0x8000;
    /// <summary>Botão Guia / Xbox (XUSB); requer driver que exponha o bit (ex.: ViGEm).</summary>
    public const ushort GAMEPAD_GUIDE = 0x0400;
}
