using System.Windows.Forms;

namespace GarraInputMonitor;

public sealed class NewTriggerDialog : Form
{
    private readonly MacroProfile _profile;
    private readonly Func<TriggerPanelSnapshot>? _livePanelSample;
    private readonly Label _comboLabel = new();
    private readonly Button _assign = new();
    private readonly ComboBox _action = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 16 };
    private bool _listening;
    /// <summary>Estado Guia L/R no tick anterior (só durante escuta) — borda de subida conclui a atribuição.</summary>
    private bool _prevGuiaCombo;
    private string? _stableComboKey;
    private long _stableComboSince;
    private GamepadButtonSet _captured = new();
    private readonly Button _ok = new();
    private readonly Button _cancel = new();
    private readonly Guid? _editId;

    public StoredTrigger? Result { get; private set; }

    public NewTriggerDialog(MacroProfile profile, Func<TriggerPanelSnapshot>? livePanelSample = null, StoredTrigger? edit = null)
    {
        _profile = profile;
        _livePanelSample = livePanelSample;
        _editId = edit?.Id;
        Text = edit == null ? "Novo gatilho" : "Editar gatilho";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(440, 220);
        BackColor = ColorTranslator.FromHtml("#140F18");
        ForeColor = Color.White;

        var lbl1 = new Label
        {
            Text = "Combinação (XInput / fundido). Guia L/R: conclui na hora. Demais: mesma combinação por 0,5 s conclui (Concluir é opcional).",
            AutoSize = true,
            MaximumSize = new Size(420, 0),
            Location = new Point(12, 10)
        };

        _comboLabel.Location = new Point(12, 32);
        _comboLabel.Size = new Size(416, 22);
        _comboLabel.Text = "(nenhuma — use Atribuir botões)";

        _assign.Text = "Atribuir botões";
        _assign.Location = new Point(12, 58);
        _assign.AutoSize = true;
        _assign.FlatStyle = FlatStyle.Flat;
        _assign.ForeColor = Color.White;
        _assign.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);
        _assign.Click += OnAssignClick;

        _poll.Tick += PollTick;

        var lbl2 = new Label { Text = "Ação:", AutoSize = true, Location = new Point(12, 96) };
        _action.Location = new Point(12, 118);
        _action.Width = 416;
        _action.BackColor = Color.FromArgb(0x22, 0x1c, 0x2a);
        _action.ForeColor = Color.White;
        FillActions();

        if (edit != null)
        {
            _captured = edit.ToCombo();
            _comboLabel.Text = _captured.IsEmpty ? "(nenhuma — use Atribuir botões)" : _captured.Format();
            SelectActionFor(edit);
        }

        _ok.Text = "OK";
        _ok.DialogResult = DialogResult.None;
        _ok.Location = new Point(268, 178);
        _ok.Size = new Size(76, 28);
        _ok.FlatStyle = FlatStyle.Flat;
        _ok.ForeColor = Color.White;
        _ok.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);
        _ok.Click += OnOk;

        _cancel.Text = "Cancelar";
        _cancel.DialogResult = DialogResult.Cancel;
        _cancel.Location = new Point(352, 178);
        _cancel.Size = new Size(76, 28);
        _cancel.FlatStyle = FlatStyle.Flat;
        _cancel.ForeColor = Color.White;
        _cancel.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);

        Controls.Add(_comboLabel);
        Controls.Add(_assign);
        Controls.Add(lbl2);
        Controls.Add(_action);
        Controls.Add(_ok);
        Controls.Add(_cancel);
        FormClosed += (_, _) => _poll.Stop();
        AcceptButton = _ok;
        CancelButton = _cancel;
    }

    private void FillActions()
    {
        _action.Items.Clear();
        foreach (var f in _profile.Functions)
            _action.Items.Add(new ActionPick($"Função: {f.Name}", TriggerActionKind.MacroFunction, f.Id, 0));

        foreach (var (label, mask) in XInputActionChoices())
            _action.Items.Add(new ActionPick($"Botão XInput: {label}", TriggerActionKind.XInputButton, null, mask));

        if (_action.Items.Count > 0)
            _action.SelectedIndex = 0;
    }

    private void SelectActionFor(StoredTrigger t)
    {
        for (var i = 0; i < _action.Items.Count; i++)
        {
            if (_action.Items[i] is not ActionPick ap)
                continue;
            if (ap.Kind != t.ActionKind)
                continue;
            if (t.ActionKind == TriggerActionKind.MacroFunction && ap.FunctionId == t.MacroFunctionId)
            {
                _action.SelectedIndex = i;
                return;
            }

            if (t.ActionKind == TriggerActionKind.XInputButton && ap.XInputMask == t.XInputActionMask)
            {
                _action.SelectedIndex = i;
                return;
            }
        }
    }

    private static IEnumerable<(string label, ushort mask)> XInputActionChoices()
    {
        yield return ("A", XInput.GAMEPAD_A);
        yield return ("B", XInput.GAMEPAD_B);
        yield return ("X", XInput.GAMEPAD_X);
        yield return ("Y", XInput.GAMEPAD_Y);
        yield return ("LB", XInput.GAMEPAD_LEFT_SHOULDER);
        yield return ("RB", XInput.GAMEPAD_RIGHT_SHOULDER);
        yield return ("Back", XInput.GAMEPAD_BACK);
        yield return ("Start", XInput.GAMEPAD_START);
        yield return ("L3", XInput.GAMEPAD_LEFT_THUMB);
        yield return ("R3", XInput.GAMEPAD_RIGHT_THUMB);
        yield return ("D-pad ↑", XInput.GAMEPAD_DPAD_UP);
        yield return ("D-pad ↓", XInput.GAMEPAD_DPAD_DOWN);
        yield return ("D-pad ←", XInput.GAMEPAD_DPAD_LEFT);
        yield return ("D-pad →", XInput.GAMEPAD_DPAD_RIGHT);
        yield return ("Guia / Xbox", XInput.GAMEPAD_GUIDE);
    }

    private void OnAssignClick(object? sender, EventArgs e)
    {
        if (!_listening)
        {
            _prevGuiaCombo = false;
            _stableComboKey = null;
            _listening = true;
            _assign.Text = "Concluir atribuição";
            _poll.Start();
        }
        else
        {
            FinalizeCaptureFromController();
            StopListeningKeepCurrentCapture();
        }
    }

    private void StopListeningKeepCurrentCapture()
    {
        _listening = false;
        _poll.Stop();
        _assign.Text = "Atribuir botões";
    }

    private void FinalizeCaptureFromController()
    {
        if (_livePanelSample != null)
        {
            var snap = _livePanelSample();
            _captured = GamepadButtonSet.FromSnapshot(in snap);
        }
        else
        {
            if (ViGEmVirtualXbox360.TryGetPhysicalXInputForPanelMerge(out var gp))
            {
                var snap = new TriggerPanelSnapshot(gp, default, false, false);
                _captured = GamepadButtonSet.FromSnapshot(in snap);
            }
        }

        _comboLabel.Text = _captured.IsEmpty ? "(nenhuma — use Atribuir botões)" : _captured.Format();
    }

    private void PollTick(object? sender, EventArgs e)
    {
        TriggerPanelSnapshot snap;
        if (_livePanelSample != null)
            snap = _livePanelSample();
        else
        {
            if (!ViGEmVirtualXbox360.TryGetPhysicalXInputForPanelMerge(out var gp))
                return;
            snap = new TriggerPanelSnapshot(gp, default, false, false);
        }

        _captured = GamepadButtonSet.FromSnapshot(in snap);
        _comboLabel.Text = _captured.IsEmpty ? "(solte tudo ou mantenha pressionado…)" : _captured.Format();

        if (!_listening)
            return;

        var guiaNow = snap.GuiaL || snap.GuiaR;
        if (guiaNow && !_prevGuiaCombo)
            StopListeningKeepCurrentCapture();
        _prevGuiaCombo = guiaNow;

        if (!_listening)
            return;

        if (_captured.IsEmpty)
        {
            _stableComboKey = null;
            return;
        }

        if (guiaNow)
        {
            _stableComboKey = null;
            return;
        }

        var key = ComboKey(_captured);
        if (key != _stableComboKey)
        {
            _stableComboKey = key;
            _stableComboSince = Environment.TickCount64;
            return;
        }

        if (Environment.TickCount64 - _stableComboSince >= 500)
            StopListeningKeepCurrentCapture();
    }

    private static string ComboKey(GamepadButtonSet s) =>
        FormattableString.Invariant(
            $"{s.Buttons:X4};LT={s.LeftTrigger};RT={s.RightTrigger};ML={s.MacroL};MR={s.MacroR};GL={s.GuiaL};GR={s.GuiaR}");

    private void OnOk(object? sender, EventArgs e)
    {
        if (_listening)
        {
            FinalizeCaptureFromController();
            StopListeningKeepCurrentCapture();
        }

        if (_captured.IsEmpty)
        {
            MessageBox.Show(this, "Atribua uma combinação (Guia: na hora; outros: 0,5 s estáveis; Concluir é opcional).", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        if (_action.SelectedItem is not ActionPick pick)
        {
            MessageBox.Show(this, "Selecione uma ação.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        Result = new StoredTrigger
        {
            Id = _editId ?? Guid.NewGuid(),
            ButtonMask = _captured.Buttons,
            LeftTrigger = _captured.LeftTrigger,
            RightTrigger = _captured.RightTrigger,
            ComboMacroL = _captured.MacroL,
            ComboMacroR = _captured.MacroR,
            ComboGuiaL = _captured.GuiaL,
            ComboGuiaR = _captured.GuiaR,
            ActionKind = pick.Kind,
            MacroFunctionId = pick.FunctionId,
            XInputActionMask = pick.XInputMask
        };
        DialogResult = DialogResult.OK;
        Close();
    }

    private sealed record ActionPick(string Label, TriggerActionKind Kind, Guid? FunctionId, ushort XInputMask)
    {
        public override string ToString() => Label;
    }
}
