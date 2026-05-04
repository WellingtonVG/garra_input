namespace GarraInputMonitor;

/// <summary>Detecta borda de subida do combo e dispara a ação do gatilho.</summary>
public sealed class MacroTriggerRuntime
{
    private readonly MacroProfile _profile;
    private readonly Action<string> _log;
    private readonly Action<Guid>? _onTriggerActivated;
    private TriggerPanelSnapshot _prev;
    private bool _hasPrev;
    private readonly Dictionary<Guid, long> _cooldownUntil = new();

    private const int CooldownMs = 280;

    public MacroTriggerRuntime(MacroProfile profile, Action<string> log, Action<Guid>? onTriggerActivated = null)
    {
        _profile = profile;
        _log = log;
        _onTriggerActivated = onTriggerActivated;
    }

    public void Process(in TriggerPanelSnapshot snapshot)
    {
        if (!_hasPrev)
        {
            _prev = snapshot;
            _hasPrev = true;
            return;
        }

        var now = Environment.TickCount64;
        foreach (var t in _profile.Triggers)
        {
            var combo = t.ToCombo();
            bool cur = combo.Matches(in snapshot);
            bool prev = combo.Matches(in _prev);
            if (!cur || prev)
                continue;

            if (_cooldownUntil.TryGetValue(t.Id, out var until) && now < until)
                continue;

            _cooldownUntil[t.Id] = now + CooldownMs;
            _onTriggerActivated?.Invoke(t.Id);
            Fire(t);
        }

        _prev = snapshot;
    }

    private void Fire(StoredTrigger t)
    {
        if (t.ActionKind == TriggerActionKind.MacroFunction && t.MacroFunctionId is { } fid)
        {
            var fn = _profile.Functions.FirstOrDefault(f => f.Id == fid);
            if (fn == null)
            {
                _log($"[gatilho] Função não encontrada (id {fid}).");
                return;
            }

            if (fn.VirtualKeys.Count == 0)
            {
                _log($"[gatilho] Função «{fn.Name}» sem teclas.");
                return;
            }

            // Teclado na borda de subida; botões de pad são mantidos pelo espelho ViGEm enquanto o combo estiver premido.
            VirtualInputSender.PlayMacroStepsKeyboardOnly(fn.VirtualKeys, _log);
            _log($"[gatilho] {t.FormatLine(_profile)}");
            return;
        }

        if (t.ActionKind == TriggerActionKind.XInputButton && t.XInputActionMask != 0)
        {
            // Pad virtual: espelho contínuo em SetMirrorHoldMask; aqui só regista o disparo.
            _log($"[gatilho] {t.FormatLine(_profile)}");
        }
    }
}
