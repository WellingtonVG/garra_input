namespace GarraInputMonitor;

/// <summary>Estado HID que o painel mostra mas não cabe em <see cref="XInput.XINPUT_GAMEPAD"/>.</summary>
public readonly record struct HidPanelExtras(bool MacroL, bool MacroR, bool LtDigital, bool RtDigital);
