using System.Text.Json;
using System.Text.Json.Serialization;

namespace GarraInputMonitor;

public enum TriggerActionKind
{
    MacroFunction = 0,
    XInputButton = 1
}

/// <summary>Estado visto pelo painel (XInput fundido + extras HID + Guia L/R como no layout).</summary>
public readonly record struct TriggerPanelSnapshot(
    XInput.XINPUT_GAMEPAD Gamepad,
    HidPanelExtras HidExtras,
    bool GuiaL,
    bool GuiaR);

/// <summary>Combinação de botões do gamepad (máscara XInput + gatilhos digitais + Macro/Guia do painel).</summary>
public sealed class GamepadButtonSet
{
    public ushort Buttons { get; set; }
    public bool LeftTrigger { get; set; }
    public bool RightTrigger { get; set; }
    public bool MacroL { get; set; }
    public bool MacroR { get; set; }
    public bool GuiaL { get; set; }
    public bool GuiaR { get; set; }

    public bool IsEmpty =>
        Buttons == 0 && !LeftTrigger && !RightTrigger && !MacroL && !MacroR && !GuiaL && !GuiaR;

    public bool Matches(in TriggerPanelSnapshot s, byte triggerThreshold = 120)
    {
        var g = s.Gamepad;
        if ((g.wButtons & Buttons) != Buttons)
            return false;
        if (LeftTrigger && g.bLeftTrigger < triggerThreshold)
            return false;
        if (RightTrigger && g.bRightTrigger < triggerThreshold)
            return false;
        if (MacroL && !s.HidExtras.MacroL)
            return false;
        if (MacroR && !s.HidExtras.MacroR)
            return false;
        if (GuiaL && !s.GuiaL)
            return false;
        if (GuiaR && !s.GuiaR)
            return false;
        return true;
    }

    public static GamepadButtonSet FromState(in XInput.XINPUT_GAMEPAD g, byte triggerThreshold = 120)
    {
        // threshold 0: não tratar analógicos como LT/RT (evita ">= 0" sempre verdadeiro em FormatXInputMask).
        var lt = triggerThreshold > 0 && g.bLeftTrigger >= triggerThreshold;
        var rt = triggerThreshold > 0 && g.bRightTrigger >= triggerThreshold;
        return new GamepadButtonSet
        {
            Buttons = g.wButtons,
            LeftTrigger = lt,
            RightTrigger = rt
        };
    }

    public string Format()
    {
        if (IsEmpty)
            return "(nenhum)";
        var parts = new List<string>();
        void Add(ushort mask, string label)
        {
            if ((Buttons & mask) != 0)
                parts.Add(label);
        }

        Add(XInput.GAMEPAD_A, "A");
        Add(XInput.GAMEPAD_B, "B");
        Add(XInput.GAMEPAD_X, "X");
        Add(XInput.GAMEPAD_Y, "Y");
        Add(XInput.GAMEPAD_DPAD_UP, "D-pad ↑");
        Add(XInput.GAMEPAD_DPAD_DOWN, "D-pad ↓");
        Add(XInput.GAMEPAD_DPAD_LEFT, "D-pad ←");
        Add(XInput.GAMEPAD_DPAD_RIGHT, "D-pad →");
        Add(XInput.GAMEPAD_START, "Start");
        Add(XInput.GAMEPAD_BACK, "Back");
        Add(XInput.GAMEPAD_LEFT_THUMB, "L3");
        Add(XInput.GAMEPAD_RIGHT_THUMB, "R3");
        Add(XInput.GAMEPAD_LEFT_SHOULDER, "LB");
        Add(XInput.GAMEPAD_RIGHT_SHOULDER, "RB");
        Add(XInput.GAMEPAD_GUIDE, "Guia (Xbox)");
        if (LeftTrigger)
            parts.Add("LT");
        if (RightTrigger)
            parts.Add("RT");
        if (MacroL)
            parts.Add("Macro L");
        if (MacroR)
            parts.Add("Macro R");
        if (GuiaL)
            parts.Add("Guia L");
        if (GuiaR)
            parts.Add("Guia R");
        return string.Join(" + ", parts);
    }

    /// <summary>Mesmo estado que o painel usa para atribuir gatilhos (inclui Macro/Guia).</summary>
    public static GamepadButtonSet FromSnapshot(in TriggerPanelSnapshot s, byte triggerThreshold = 120)
    {
        var g = s.Gamepad;
        var r = FromState(in g, triggerThreshold);
        r.MacroL = s.HidExtras.MacroL;
        r.MacroR = s.HidExtras.MacroR;
        r.GuiaL = s.GuiaL;
        r.GuiaR = s.GuiaR;
        return r;
    }
}

public sealed class StoredFunction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public List<int> VirtualKeys { get; set; } = new();
}

public sealed class StoredTrigger
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ushort ButtonMask { get; set; }
    public bool LeftTrigger { get; set; }
    public bool RightTrigger { get; set; }
    public bool ComboMacroL { get; set; }
    public bool ComboMacroR { get; set; }
    public bool ComboGuiaL { get; set; }
    public bool ComboGuiaR { get; set; }
    public TriggerActionKind ActionKind { get; set; }
    public Guid? MacroFunctionId { get; set; }
    /// <summary>Máscara de botão XInput quando <see cref="ActionKind"/> é <see cref="TriggerActionKind.XInputButton"/>.</summary>
    public ushort XInputActionMask { get; set; }

    public GamepadButtonSet ToCombo() => new()
    {
        Buttons = ButtonMask,
        LeftTrigger = LeftTrigger,
        RightTrigger = RightTrigger,
        MacroL = ComboMacroL,
        MacroR = ComboMacroR,
        GuiaL = ComboGuiaL,
        GuiaR = ComboGuiaR
    };

    public string DescribeAction(MacroProfile profile)
    {
        if (ActionKind == TriggerActionKind.MacroFunction && MacroFunctionId is { } fid)
        {
            var f = profile.Functions.FirstOrDefault(x => x.Id == fid);
            return f != null ? $"função «{f.Name}»" : "função (removida)";
        }

        if (ActionKind == TriggerActionKind.XInputButton && XInputActionMask != 0)
            return $"XInput: {FormatXInputMask(XInputActionMask)}";
        return "(sem ação)";
    }

    public string FormatLine(MacroProfile profile) =>
        $"{ToCombo().Format()} → {DescribeAction(profile)}";

    public static string FormatXInputMask(ushort mask)
    {
        var g = new XInput.XINPUT_GAMEPAD { wButtons = mask };
        return GamepadButtonSet.FromState(in g, 0).Format();
    }
}

public sealed class MacroProfile
{
    public List<StoredFunction> Functions { get; set; } = new();
    public List<StoredTrigger> Triggers { get; set; } = new();

    public static string ProfilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GarraInput", "macro_profile.json");

    public static MacroProfile LoadOrCreate()
    {
        try
        {
            var path = ProfilePath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var p = JsonSerializer.Deserialize<MacroProfile>(json, JsonOptions);
                if (p != null)
                {
                    p.Functions ??= new List<StoredFunction>();
                    p.Triggers ??= new List<StoredTrigger>();
                    return p;
                }
            }
        }
        catch
        {
            /* ignora */
        }

        return new MacroProfile();
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(ProfilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(ProfilePath, json);
        }
        catch
        {
            /* ignora */
        }
    }

    /// <summary>
    /// União das máscaras XInput dos gatilhos «premidos» na lista (mesmo critério que o destaque laranja, incl. período de graça).
    /// </summary>
    public ushort ComputeVirtualMirrorHoldMaskForHeldTriggers(IReadOnlySet<Guid> heldTriggerIds)
    {
        ushort m = 0;
        foreach (var t in Triggers)
        {
            if (!heldTriggerIds.Contains(t.Id))
                continue;

            if (t.ActionKind == TriggerActionKind.XInputButton && t.XInputActionMask != 0)
            {
                m |= t.XInputActionMask;
                continue;
            }

            if (t.ActionKind != TriggerActionKind.MacroFunction || t.MacroFunctionId is not { } fid)
                continue;

            var fn = Functions.FirstOrDefault(f => f.Id == fid);
            if (fn == null)
                continue;

            foreach (var vk in fn.VirtualKeys)
            {
                if (MacroVirtualCodes.IsPadPulse(vk))
                    m |= (ushort)(vk & 0xFFFF);
            }
        }

        return m;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
