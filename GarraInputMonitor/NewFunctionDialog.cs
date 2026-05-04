using System.Windows.Forms;

namespace GarraInputMonitor;

public sealed class NewFunctionDialog : Form
{
    private readonly TextBox _name = new();
    private readonly ListBox _keys = new();
    private readonly ComboBox _pick = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _add = new();
    private readonly Button _remove = new();
    private readonly Button _ok = new();
    private readonly Button _cancel = new();
    private readonly List<int> _steps = new();
    private readonly Guid? _editId;

    public StoredFunction? Result { get; private set; }

    public NewFunctionDialog(StoredFunction? edit = null)
    {
        _editId = edit?.Id;
        Text = edit == null ? "Nova função" : "Editar função";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(420, 380);
        BackColor = ColorTranslator.FromHtml("#140F18");
        ForeColor = Color.White;

        var lblName = new Label { Text = "Nome:", AutoSize = true, Location = new Point(12, 14) };
        _name.Location = new Point(12, 36);
        _name.Width = 396;
        _name.BackColor = Color.FromArgb(0x22, 0x1c, 0x2a);
        _name.ForeColor = Color.White;

        var lblKeys = new Label
        {
            Text = "Teclas e botões (acorde de teclas; cada botão de pad = um pulso no Xbox 360 virtual):",
            AutoSize = true,
            MaximumSize = new Size(400, 0),
            Location = new Point(12, 68)
        };
        _keys.Location = new Point(12, 108);
        _keys.Size = new Size(396, 150);
        _keys.BackColor = Color.FromArgb(0x22, 0x1c, 0x2a);
        _keys.ForeColor = Color.White;
        _keys.BorderStyle = BorderStyle.FixedSingle;

        _pick.Location = new Point(12, 268);
        _pick.Width = 260;
        _pick.BackColor = Color.FromArgb(0x22, 0x1c, 0x2a);
        _pick.ForeColor = Color.White;
        FillKeyPicker();

        _add.Text = "Adicionar";
        _add.Location = new Point(280, 266);
        _add.AutoSize = true;
        _add.FlatStyle = FlatStyle.Flat;
        _add.ForeColor = Color.White;
        _add.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);
        _add.Click += (_, _) => AddSelectedKey();

        _remove.Text = "Remover";
        _remove.Location = new Point(12, 306);
        _remove.AutoSize = true;
        _remove.FlatStyle = FlatStyle.Flat;
        _remove.ForeColor = Color.White;
        _remove.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);
        _remove.Click += (_, _) => RemoveSelected();

        _ok.Text = "OK";
        _ok.DialogResult = DialogResult.None;
        _ok.Location = new Point(248, 338);
        _ok.Size = new Size(76, 28);
        _ok.FlatStyle = FlatStyle.Flat;
        _ok.ForeColor = Color.White;
        _ok.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);
        _ok.Click += OnOk;

        _cancel.Text = "Cancelar";
        _cancel.DialogResult = DialogResult.Cancel;
        _cancel.Location = new Point(332, 338);
        _cancel.Size = new Size(76, 28);
        _cancel.FlatStyle = FlatStyle.Flat;
        _cancel.ForeColor = Color.White;
        _cancel.BackColor = Color.FromArgb(0x35, 0x2a, 0x42);

        Controls.Add(lblName);
        Controls.Add(_name);
        Controls.Add(lblKeys);
        Controls.Add(_keys);
        Controls.Add(_pick);
        Controls.Add(_add);
        Controls.Add(_remove);
        Controls.Add(_ok);
        Controls.Add(_cancel);
        AcceptButton = _ok;
        CancelButton = _cancel;

        if (edit != null)
        {
            _name.Text = edit.Name;
            foreach (var code in edit.VirtualKeys)
            {
                _steps.Add(code);
                _keys.Items.Add(StepDisplay(code));
            }
        }
    }

    private static string StepDisplay(int code)
    {
        if (code >= MacroVirtualCodes.PadPulseTag && code <= MacroVirtualCodes.PadPulseTag + 0xFFFF)
        {
            var mask = (ushort)(code & 0xFFFF);
            return StoredTrigger.FormatXInputMask(mask);
        }

        return $"{VkDisplay(code)} (0x{code:X})";
    }

    private static string VkDisplay(int vk)
    {
        if (vk is < 0 or > 255)
            return $"Código 0x{vk:X}";

        try
        {
            var k = (Keys)vk;
            if (k == Keys.LWin)
                return "Windows esquerdo";
            if (k == Keys.RWin)
                return "Windows direito";
            if (k == Keys.Apps)
                return "Menu contexto (Apps)";
            if (k is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.F1 and <= Keys.F24)
                return k.ToString();
        }
        catch
        {
            /* ignore */
        }

        return $"VK 0x{vk:X2}";
    }

    private void FillKeyPicker()
    {
        void AddKey(int code, string label) => _pick.Items.Add(new KeyPick(code, label));
        void AddVk(ushort vk, string label) => AddKey(vk, label);
        void AddPad(ushort mask, string label) => AddKey(MacroVirtualCodes.PadPulse(mask), label);

        for (char c = 'A'; c <= 'Z'; c++)
            AddVk((ushort)c, $"Letra {c}");
        for (char d = '0'; d <= '9'; d++)
            AddVk((ushort)d, $"Dígito {d}");
        for (var i = 1; i <= 12; i++)
            AddVk((ushort)(0x70 + i - 1), $"F{i}");
        AddVk(0x20, "Espaço");
        AddVk(0x0D, "Enter");
        AddVk(0x1B, "Esc");
        AddVk(0x09, "Tab");
        AddVk(0x08, "Backspace");
        AddVk(0x2E, "Delete");
        AddVk(0x24, "Home");
        AddVk(0x23, "End");
        AddVk(0x21, "Page Up");
        AddVk(0x22, "Page Down");
        AddVk(0x25, "Seta ←");
        AddVk(0x26, "Seta ↑");
        AddVk(0x27, "Seta →");
        AddVk(0x28, "Seta ↓");
        AddVk(0x10, "Shift (VK)");
        AddVk(0x11, "Ctrl (VK)");
        AddVk(0x12, "Alt (VK)");
        AddVk(0x5B, "Windows esquerdo");
        AddVk(0x5C, "Windows direito");
        AddVk(0x5D, "Menu contexto (Apps)");

        AddPad(XInput.GAMEPAD_A, "Pad: A");
        AddPad(XInput.GAMEPAD_B, "Pad: B");
        AddPad(XInput.GAMEPAD_X, "Pad: X");
        AddPad(XInput.GAMEPAD_Y, "Pad: Y");
        AddPad(XInput.GAMEPAD_LEFT_SHOULDER, "Pad: LB");
        AddPad(XInput.GAMEPAD_RIGHT_SHOULDER, "Pad: RB");
        AddPad(XInput.GAMEPAD_BACK, "Pad: Back");
        AddPad(XInput.GAMEPAD_START, "Pad: Start");
        AddPad(XInput.GAMEPAD_LEFT_THUMB, "Pad: L3");
        AddPad(XInput.GAMEPAD_RIGHT_THUMB, "Pad: R3");
        AddPad(XInput.GAMEPAD_DPAD_UP, "Pad: D-pad ↑");
        AddPad(XInput.GAMEPAD_DPAD_DOWN, "Pad: D-pad ↓");
        AddPad(XInput.GAMEPAD_DPAD_LEFT, "Pad: D-pad ←");
        AddPad(XInput.GAMEPAD_DPAD_RIGHT, "Pad: D-pad →");
        AddPad(XInput.GAMEPAD_GUIDE, "Pad: Guia / Xbox");
    }

    private void AddSelectedKey()
    {
        if (_pick.SelectedItem is not KeyPick kp)
            return;
        _steps.Add(kp.Code);
        _keys.Items.Add(StepDisplay(kp.Code));
    }

    private void RemoveSelected()
    {
        var i = _keys.SelectedIndex;
        if (i < 0 || i >= _steps.Count)
            return;
        _steps.RemoveAt(i);
        _keys.Items.RemoveAt(i);
    }

    private void OnOk(object? sender, EventArgs e)
    {
        var name = _name.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(this, "Informe um nome para a função.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        if (_steps.Count == 0)
        {
            MessageBox.Show(this, "Adicione pelo menos uma tecla ou botão de pad.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.None;
            return;
        }

        Result = new StoredFunction
        {
            Id = _editId ?? Guid.NewGuid(),
            Name = name,
            VirtualKeys = _steps.ToList()
        };
        DialogResult = DialogResult.OK;
        Close();
    }

    private sealed record KeyPick(int Code, string Label)
    {
        public override string ToString() => $"{Label} (0x{Code:X})";
    }
}
