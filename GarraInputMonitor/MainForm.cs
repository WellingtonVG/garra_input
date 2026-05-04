using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GarraInputMonitor;

public sealed class MainForm : Form
{
    private static readonly Color LogBack = ColorTranslator.FromHtml("#140F18");
    private static readonly Color ChromeBack = ColorTranslator.FromHtml("#140F18");

    private readonly ListBox _log = new();
    private readonly ToolTip _logPauseToolTip = new();
    private readonly CheckBox _pauseLogCheck = new()
    {
        Text = "Pausar log",
        AutoSize = true,
        ForeColor = Color.White,
        BackColor = LogBack,
        UseVisualStyleBackColor = false,
        Cursor = Cursors.Hand,
        Margin = new Padding(0, 2, 0, 0)
    };
    private readonly TableLayoutPanel _leftRoot = new() { Dock = DockStyle.Fill };
    private readonly TableLayoutPanel _leftBottomRow = new() { Dock = DockStyle.Fill };
    private readonly ListBox _triggersList = new();
    private readonly ListBox _functionsList = new();
    private readonly SplitContainer _split = new();
    private readonly GamepadLayoutPanel _gamepad = new();
    private readonly MacroProfile _macroProfile = MacroProfile.LoadOrCreate();
    private readonly MacroTriggerRuntime _macroRuntime;
    private readonly System.Windows.Forms.Timer _xinputTimer = new() { Interval = 16 };
    private readonly System.Windows.Forms.Timer _menuFlashTimer = new() { Interval = 20 };

    private readonly HashSet<Guid> _triggerHoldHighlight = new();
    private readonly HashSet<Guid> _scratchTriggerHighlight = new();
    /// <summary>Quando <see cref="GamepadButtonSet.Matches"/> falha por um instante (merge XInput/ViGEm/HID), mantém o laranja até este tick.</summary>
    private readonly Dictionary<Guid, long> _triggerHighlightGraceUntil = new();
    private static readonly Color TriggerHoldOrange = Color.FromArgb(0xc8, 0x62, 0x18);

    private XInput.XINPUT_GAMEPAD _lastPanelGamepad;
    private HidPanelExtras _lastPanelHidExtras;
    private long _menuLFlashUntil;
    private long _menuRFlashUntil;

    private readonly List<HidReportSession> _sessions = new();
    private readonly Queue<string> _logPausedQueue = new();
    private string? _lastLogPayload;
    private bool _rawKeyboardRegistered;
    private long _lastHidGamepadTick;
    /// <summary>Espelho ViGEm só depois de <see cref="ViGEmVirtualXbox360.TryInitialize"/> correr fora da UI (evita bloquear o timer).</summary>
    private bool _readyForViGEmMirror;

    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const ushort RI_KEY_BREAK = 1;
    private const ushort RI_KEY_E0 = 2;
    private const ushort RI_KEY_E1 = 4;
    private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    private const ushort HID_USAGE_GENERIC_KEYBOARD = 0x06;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RIDEV_REMOVE = 0x00000001;

    public MainForm()
    {
        _macroRuntime = new MacroTriggerRuntime(_macroProfile, s => AppendLine(s, bypassDedupe: true), onTriggerActivated: null);

        Text = "Garra Input — monitor HID bruto (modo driver usuário)";
        MinimumSize = new Size(960, 620);
        Size = new Size(1100, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = ChromeBack;

        _split.Dock = DockStyle.Fill;
        _split.Orientation = Orientation.Vertical;
        _split.Panel1MinSize = 0;
        _split.Panel2MinSize = 0;
        _split.SplitterWidth = 5;
        _split.BackColor = Color.FromArgb(0x30, 0x28, 0x38);
        _split.Panel1.BackColor = LogBack;
        _split.Panel2.BackColor = _gamepad.BackColor;

        _log.Dock = DockStyle.Fill;
        _log.Font = new Font(FontFamily.GenericMonospace, 10.5f);
        _log.HorizontalScrollbar = true;
        _log.BorderStyle = BorderStyle.None;
        _log.BackColor = LogBack;
        _log.ForeColor = Color.White;
        _log.DrawMode = DrawMode.OwnerDrawFixed;
        _log.ItemHeight = 20;
        _log.DrawItem += Log_DrawItem;

        _leftRoot.ColumnCount = 1;
        _leftRoot.RowCount = 3;
        _leftRoot.BackColor = LogBack;
        _leftRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 36f));
        _leftRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 62f));
        _leftRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 38f));

        _leftBottomRow.ColumnCount = 2;
        _leftBottomRow.RowCount = 1;
        _leftBottomRow.BackColor = Color.FromArgb(0x30, 0x28, 0x38);
        _leftBottomRow.Padding = new Padding(4, 2, 4, 4);
        _leftBottomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _leftBottomRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        var monoSmall = new Font(FontFamily.GenericMonospace, 9.5f);
        void StyleMacroList(ListBox lb)
        {
            lb.Dock = DockStyle.Fill;
            lb.BorderStyle = BorderStyle.None;
            lb.BackColor = LogBack;
            lb.ForeColor = Color.White;
            lb.IntegralHeight = false;
            lb.Font = monoSmall;
        }

        StyleMacroList(_triggersList);
        StyleMacroList(_functionsList);

        var ctxTriggers = new ContextMenuStrip();
        ctxTriggers.Items.Add("Editar", null, (_, _) => OnEditTrigger());
        ctxTriggers.Items.Add("Excluir", null, (_, _) => OnDeleteTrigger());
        ctxTriggers.Opening += (_, e) =>
        {
            if (_triggersList.SelectedIndex < 0)
                e.Cancel = true;
        };
        _triggersList.ContextMenuStrip = ctxTriggers;
        _triggersList.MouseDown += ListSelectOnRightClick;
        _triggersList.DoubleClick += (_, _) => OnEditTrigger();
        _triggersList.DrawMode = DrawMode.OwnerDrawFixed;
        _triggersList.ItemHeight = 20;
        _triggersList.DrawItem += TriggersList_DrawItem;

        var ctxFunctions = new ContextMenuStrip();
        ctxFunctions.Items.Add("Editar", null, (_, _) => OnEditFunction());
        ctxFunctions.Items.Add("Excluir", null, (_, _) => OnDeleteFunction());
        ctxFunctions.Opening += (_, e) =>
        {
            if (_functionsList.SelectedIndex < 0)
                e.Cancel = true;
        };
        _functionsList.ContextMenuStrip = ctxFunctions;
        _functionsList.MouseDown += ListSelectOnRightClick;
        _functionsList.DoubleClick += (_, _) => OnEditFunction();

        var btnNewTrigger = new Button
        {
            Text = "Novo gatilho",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(0x35, 0x2a, 0x42),
            Margin = new Padding(6, 4, 6, 6)
        };
        btnNewTrigger.Click += (_, _) => OnNewTrigger();

        var btnNewFunction = new Button
        {
            Text = "Cadastrar nova função",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(0x35, 0x2a, 0x42),
            Margin = new Padding(6, 4, 6, 6)
        };
        btnNewFunction.Click += (_, _) => OnNewFunction();

        var leftTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 4, 0) };
        leftTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        leftTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        leftTable.Controls.Add(_triggersList, 0, 0);
        leftTable.Controls.Add(btnNewTrigger, 0, 1);

        var rightTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(4, 0, 0, 0) };
        rightTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        rightTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        rightTable.Controls.Add(_functionsList, 0, 0);
        rightTable.Controls.Add(btnNewFunction, 0, 1);

        _leftBottomRow.Controls.Add(leftTable, 0, 0);
        _leftBottomRow.Controls.Add(rightTable, 1, 0);

        var logToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(8, 6, 8, 4),
            BackColor = LogBack,
            AutoScroll = false
        };
        _pauseLogCheck.CheckedChanged += (_, _) =>
        {
            if (_pauseLogCheck.Checked)
                return;
            FlushLogPausedQueue();
        };
        logToolbar.Controls.Add(_pauseLogCheck);
        _logPauseToolTip.SetToolTip(_pauseLogCheck, "Apenas congela a lista de texto. Monitoramento, HID e layout à direita continuam.");

        _leftRoot.Controls.Add(logToolbar, 0, 0);
        _leftRoot.Controls.Add(_log, 0, 1);
        _leftRoot.Controls.Add(_leftBottomRow, 0, 2);

        _gamepad.Dock = DockStyle.Fill;

        _split.Panel1.Controls.Add(_leftRoot);
        _split.Panel2.Controls.Add(_gamepad);

        Controls.Add(_split);

        Load += OnFormLoad;
        Shown += OnFormFirstShownLoadDevices;
        Resize += (_, _) => SetSplitRatio();
        FormClosed += (_, _) =>
        {
            _xinputTimer.Stop();
            _menuFlashTimer.Stop();
            ViGEmVirtualXbox360.Instance.Dispose();
            StopSessions();
            UnregisterRawKeyboard();
        };

        _xinputTimer.Tick += PollXInput;
        _menuFlashTimer.Tick += OnMenuFlashTimerTick;
    }

    private void SetSplitRatio()
    {
        if (_split.Width <= _split.Panel1MinSize + _split.Panel2MinSize + _split.SplitterWidth)
            return;
        var target = (int)(_split.Width * 0.52f);
        if (target >= _split.Panel1MinSize && _split.Width - target - _split.SplitterWidth >= _split.Panel2MinSize)
            _split.SplitterDistance = target;
    }

    private void RefreshMacroLists()
    {
        _triggersList.Items.Clear();
        foreach (var t in _macroProfile.Triggers)
            _triggersList.Items.Add(new TriggerListRow(t.Id, t.FormatLine(_macroProfile)));

        _functionsList.Items.Clear();
        foreach (var f in _macroProfile.Functions)
            _functionsList.Items.Add(f.Name);

        PruneOrphanTriggerHighlightState();

        UpdateTriggerHoldHighlight(BuildTriggerPanelSnapshot());
    }

    private static void ListSelectOnRightClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || sender is not ListBox lb)
            return;
        var i = lb.IndexFromPoint(e.Location);
        if (i >= 0)
            lb.SelectedIndex = i;
    }

    private void OnNewFunction()
    {
        using var d = new NewFunctionDialog();
        if (d.ShowDialog(this) != DialogResult.OK || d.Result == null)
            return;

        _macroProfile.Functions.Add(d.Result);
        _macroProfile.Save();
        RefreshMacroLists();
    }

    private void OnEditFunction()
    {
        var i = _functionsList.SelectedIndex;
        if (i < 0 || i >= _macroProfile.Functions.Count)
            return;

        var existing = _macroProfile.Functions[i];
        using var d = new NewFunctionDialog(existing);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result == null)
            return;

        _macroProfile.Functions[i] = d.Result;
        _macroProfile.Save();
        RefreshMacroLists();
    }

    private void OnDeleteFunction()
    {
        var i = _functionsList.SelectedIndex;
        if (i < 0 || i >= _macroProfile.Functions.Count)
            return;

        var f = _macroProfile.Functions[i];
        var dependent = _macroProfile.Triggers.Count(t =>
            t.ActionKind == TriggerActionKind.MacroFunction && t.MacroFunctionId == f.Id);
        var msg = dependent > 0
            ? $"A função «{f.Name}» é usada por {dependent} gatilho(s). Excluir a função e remover esses gatilhos?"
            : $"Excluir a função «{f.Name}»?";
        if (MessageBox.Show(this, msg, "Confirmar exclusão", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _macroProfile.Triggers.RemoveAll(t =>
            t.ActionKind == TriggerActionKind.MacroFunction && t.MacroFunctionId == f.Id);
        _macroProfile.Functions.RemoveAt(i);
        _macroProfile.Save();
        RefreshMacroLists();
    }

    private TriggerPanelSnapshot BuildTriggerPanelSnapshot()
    {
        var now = Environment.TickCount64;
        return new TriggerPanelSnapshot(_lastPanelGamepad, _lastPanelHidExtras,
            now < _menuLFlashUntil, now < _menuRFlashUntil);
    }

    private void OnNewTrigger()
    {
        using var d = new NewTriggerDialog(_macroProfile, BuildTriggerPanelSnapshot);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result == null)
            return;

        _macroProfile.Triggers.Add(d.Result);
        _macroProfile.Save();
        RefreshMacroLists();
    }

    private void OnEditTrigger()
    {
        var i = _triggersList.SelectedIndex;
        if (i < 0 || i >= _macroProfile.Triggers.Count)
            return;

        var existing = _macroProfile.Triggers[i];
        using var d = new NewTriggerDialog(_macroProfile, BuildTriggerPanelSnapshot, existing);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result == null)
            return;

        _macroProfile.Triggers[i] = d.Result;
        _macroProfile.Save();
        RefreshMacroLists();
    }

    private void OnDeleteTrigger()
    {
        var i = _triggersList.SelectedIndex;
        if (i < 0 || i >= _macroProfile.Triggers.Count)
            return;

        var t = _macroProfile.Triggers[i];
        if (MessageBox.Show(this, $"Excluir o gatilho «{t.FormatLine(_macroProfile)}»?", "Confirmar exclusão",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _macroProfile.Triggers.RemoveAt(i);
        _macroProfile.Save();
        RefreshMacroLists();
    }

    /// <summary>
    /// Mantém laranja enquanto a combinação coincide com o painel; período de graça (~90 ms) quando deixa de coincidir
    /// para evitar piscar com relatórios HID ou XInput instável (ex.: pulso ViGEm no mesmo índice).
    /// </summary>
    private void UpdateTriggerHoldHighlight(in TriggerPanelSnapshot snap)
    {
        const long graceMs = 90;
        var now = Environment.TickCount64;
        _scratchTriggerHighlight.Clear();

        foreach (var t in _macroProfile.Triggers)
        {
            var id = t.Id;
            if (t.ToCombo().Matches(in snap))
            {
                _triggerHighlightGraceUntil.Remove(id);
                _scratchTriggerHighlight.Add(id);
                continue;
            }

            if (!_triggerHoldHighlight.Contains(id))
                continue;

            if (!_triggerHighlightGraceUntil.TryGetValue(id, out var until))
            {
                until = now + graceMs;
                _triggerHighlightGraceUntil[id] = until;
            }

            if (now < until)
                _scratchTriggerHighlight.Add(id);
            else
                _triggerHighlightGraceUntil.Remove(id);
        }

        if (_triggerHoldHighlight.SetEquals(_scratchTriggerHighlight))
        {
            ApplyVirtualMirrorHold();
            return;
        }

        _triggerHoldHighlight.Clear();
        foreach (var id in _scratchTriggerHighlight)
            _triggerHoldHighlight.Add(id);
        _triggersList.Invalidate();
        ApplyVirtualMirrorHold();
    }

    /// <summary>Espelha no ViGEm os botões dos gatilhos em destaque (laranja), alinhado ao período de graça da lista.</summary>
    private void ApplyVirtualMirrorHold()
    {
        if (!_readyForViGEmMirror)
            return;

        var mask = _macroProfile.ComputeVirtualMirrorHoldMaskForHeldTriggers(_triggerHoldHighlight);
        ViGEmVirtualXbox360.Instance.SetMirrorHoldMask(mask,
            s => AppendLine(s, bypassDedupe: true));
    }

    private void PruneOrphanTriggerHighlightState()
    {
        var keep = new HashSet<Guid>(_macroProfile.Triggers.Select(t => t.Id));
        foreach (var key in _triggerHighlightGraceUntil.Keys.ToArray())
        {
            if (!keep.Contains(key))
                _triggerHighlightGraceUntil.Remove(key);
        }

        foreach (var id in _triggerHoldHighlight.ToArray())
        {
            if (!keep.Contains(id))
                _triggerHoldHighlight.Remove(id);
        }
    }

    private void TriggersList_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0)
            return;

        var row = _triggersList.Items[e.Index] as TriggerListRow;
        var text = row?.ToString() ?? _triggersList.Items[e.Index]?.ToString() ?? "";

        bool held = row != null && _triggerHoldHighlight.Contains(row.TriggerId);

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        Color bg;
        if (held)
            bg = TriggerHoldOrange;
        else if (selected)
            bg = Color.FromArgb(0x2a, 0x24, 0x34);
        else
            bg = LogBack;

        using var br = new SolidBrush(bg);
        e.Graphics.FillRectangle(br, e.Bounds);

        TextRenderer.DrawText(e.Graphics, text, _triggersList.Font, e.Bounds, Color.White,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        if ((e.State & DrawItemState.Focus) != 0)
            e.DrawFocusRectangle();
    }

    private void Log_DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0)
            return;

        bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var bg = selected ? Color.FromArgb(0x2a, 0x24, 0x34) : LogBack;
        using var br = new SolidBrush(bg);
        e.Graphics.FillRectangle(br, e.Bounds);

        var text = _log.Items[e.Index]?.ToString() ?? "";
        TextRenderer.DrawText(e.Graphics, text, _log.Font, e.Bounds, Color.White,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        if ((e.State & DrawItemState.Focus) != 0)
            e.DrawFocusRectangle();
    }

    private void PollXInput(object? sender, EventArgs e)
    {
        // Refrescar destaque mesmo quando o HID bloqueia o refresh abaixo — senão o temporizador de graça não avança e o laranja “pisca”.
        UpdateTriggerHoldHighlight(BuildTriggerPanelSnapshot());

        const long hidFreshMs = 150;
        if (Environment.TickCount64 - _lastHidGamepadTick < hidFreshMs)
            return;

        if (ViGEmVirtualXbox360.TryGetPhysicalXInputForPanelMerge(out var gp))
            PushGamepadPanel(gp, default);
        else
        {
            var empty = default(XInput.XINPUT_GAMEPAD);
            PushGamepadPanel(empty, default);
        }
    }

    /// <summary>Atualiza o painel a partir do relatório HID físico (botões mapeados no HID; resto fundido com XInput).</summary>
    private void ApplyHidGamepadFromReport(XInput.XINPUT_GAMEPAD gp, HidPanelExtras hidExtras)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => ApplyHidGamepadFromReport(gp, hidExtras));
            return;
        }

        _lastHidGamepadTick = Environment.TickCount64;

        const ushort faceMask =
            XInput.GAMEPAD_A | XInput.GAMEPAD_B | XInput.GAMEPAD_X | XInput.GAMEPAD_Y;
        const ushort dpadMask =
            XInput.GAMEPAD_DPAD_UP | XInput.GAMEPAD_DPAD_DOWN | XInput.GAMEPAD_DPAD_LEFT | XInput.GAMEPAD_DPAD_RIGHT;
        const ushort miscMask =
            XInput.GAMEPAD_LEFT_SHOULDER | XInput.GAMEPAD_RIGHT_SHOULDER
            | XInput.GAMEPAD_BACK | XInput.GAMEPAD_START
            | XInput.GAMEPAD_LEFT_THUMB | XInput.GAMEPAD_RIGHT_THUMB;
        const ushort hidButtonMask = faceMask | dpadMask | miscMask;

        var merged = gp;
        if (ViGEmVirtualXbox360.TryGetPhysicalXInputForPanelMerge(out var x))
        {
            // Botões mapeados no HID: vêm só do relatório HID (nunca do XInput, que pode ser o ViGEm em eco).
            merged.wButtons = (ushort)((x.wButtons & ~hidButtonMask) | (gp.wButtons & hidButtonMask));
            // Não usar Max com XInput: em vários dispositivos LT/RT em XInput ficam em 255 e “engoliam” o analógico HID.
            merged.bLeftTrigger = gp.bLeftTrigger != 0 || hidExtras.LtDigital ? gp.bLeftTrigger : x.bLeftTrigger;
            merged.bRightTrigger = gp.bRightTrigger != 0 || hidExtras.RtDigital ? gp.bRightTrigger : x.bRightTrigger;
            merged.sThumbLX = gp.sThumbLX;
            merged.sThumbLY = gp.sThumbLY;
            merged.sThumbRX = gp.sThumbRX;
            merged.sThumbRY = gp.sThumbRY;
        }

        PushGamepadPanel(merged, hidExtras);
    }

    private void PushGamepadPanel(XInput.XINPUT_GAMEPAD gp, in HidPanelExtras hidExtras)
    {
        _lastPanelGamepad = gp;
        _lastPanelHidExtras = hidExtras;
        var now = Environment.TickCount64;
        bool menuL = now < _menuLFlashUntil;
        bool menuR = now < _menuRFlashUntil;
        var g = gp;
        var h = hidExtras;
        _gamepad.SetGamepadState(ref g, menuL, menuR, h);
        var snap = new TriggerPanelSnapshot(gp, h, menuL, menuR);
        UpdateTriggerHoldHighlight(in snap);
        _macroRuntime.Process(in snap);
    }

    private void OnMenuFlashTimerTick(object? sender, EventArgs e)
    {
        var now = Environment.TickCount64;
        if (now >= _menuLFlashUntil && now >= _menuRFlashUntil)
            _menuFlashTimer.Stop();
        PushGamepadPanel(_lastPanelGamepad, in _lastPanelHidExtras);
    }

    private void PulseMenuL()
    {
        if (InvokeRequired)
        {
            BeginInvoke(PulseMenuL);
            return;
        }

        _menuLFlashUntil = Environment.TickCount64 + 100;
        PushGamepadPanel(_lastPanelGamepad, in _lastPanelHidExtras);
        _menuFlashTimer.Start();
    }

    private void PulseMenuR()
    {
        if (InvokeRequired)
        {
            BeginInvoke(PulseMenuR);
            return;
        }

        _menuRFlashUntil = Environment.TickCount64 + 100;
        PushGamepadPanel(_lastPanelGamepad, in _lastPanelHidExtras);
        _menuFlashTimer.Start();
    }

    private void OnFormLoad(object? sender, EventArgs e)
    {
        _split.Panel1MinSize = 320;
        _split.Panel2MinSize = 340;
        TryRegisterRawKeyboard();
        SetSplitRatio();
        RefreshMacroLists();
        // HID + ViGEm + timer: ver OnFormFirstShownLoadDevices (evita bloquear o primeiro paint —
        // EnumerateGamepadHidPaths abre cada candidato para ler CAPS).
    }

    private void OnFormFirstShownLoadDevices(object? sender, EventArgs e)
    {
        Shown -= OnFormFirstShownLoadDevices;
        AppendLine("[---] A enumerar controlos HID em segundo plano (a janela deve responder já)…");

        Task.Run(() =>
        {
            List<HidNative.HidPathInfo> paths = new();
            try
            {
                paths = HidNative.EnumerateGamepadHidPaths();
            }
            catch (Exception ex)
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(() => AppendLine($"[---] Falha na enumeração HID: {ex.Message}"));
            }

            if (IsDisposed)
                return;

            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;

                StartHidSessionsFromPaths(paths);
                _xinputTimer.Start();

                Task.Run(() =>
                {
                    ViGEmVirtualXbox360.Instance.TryInitialize(s => AppendLine(s, bypassDedupe: true));

                    if (IsDisposed || !IsHandleCreated)
                        return;

                    BeginInvoke(() =>
                    {
                        if (IsDisposed)
                            return;
                        _readyForViGEmMirror = true;
                        ApplyVirtualMirrorHold();
                    });
                });
            });
        });
    }

    /// <summary>Abre sessões de leitura para os caminhos já enumerados (thread UI).</summary>
    private void StartHidSessionsFromPaths(List<HidNative.HidPathInfo> paths)
    {
        StopSessions();
        _lastLogPayload = null;
        _lastHidGamepadTick = 0;

        AppendLine(paths.Count > 0
            ? $"[---] Interfaces HID de gamepad/joystick (filtro por uso): {paths.Count} ---"
            : "[---] Nenhum HID classificado como Joystick/Game Pad — não abrimos teclados/ratos/outros dispositivos.");

        var opened = 0;
        foreach (var info in paths)
        {
            var s = new HidReportSession(msg => AppendLine(msg), ApplyHidGamepadFromReport);
            if (s.TryStart(info.Path))
            {
                _sessions.Add(s);
                opened++;
            }
        }

        AppendLine(opened == 0
            ? "[---] Nenhum HID aberto. Execute como Admin ou feche software que monopolize o dispositivo."
            : $"[---] Sessões HID ativas: {opened}");
    }

    /// <summary>Recarrega HID (mesmo fluxo assíncrono que no arranque).</summary>
    private void Restart()
    {
        Task.Run(() =>
        {
            List<HidNative.HidPathInfo> paths;
            try
            {
                paths = HidNative.EnumerateGamepadHidPaths();
            }
            catch
            {
                paths = new List<HidNative.HidPathInfo>();
            }

            if (IsDisposed)
                return;

            BeginInvoke(() =>
            {
                if (IsDisposed)
                    return;
                StartHidSessionsFromPaths(paths);
                ApplyVirtualMirrorHold();
            });
        });
    }

    private void StopSessions()
    {
        foreach (var s in _sessions)
            s.Dispose();
        _sessions.Clear();
    }

    /// <param name="bypassDedupe">Teclas e eventos que devem repetir (ex.: mesma tecla duas vezes).</param>
    private void AppendLine(string line, bool bypassDedupe = false)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => AppendLine(line, bypassDedupe));
            return;
        }

        if (!bypassDedupe && line == _lastLogPayload)
            return;

        var ts = DateTime.Now.ToString("HH:mm:ss.fff");
        var full = $"[{ts}] {line}";
        _lastLogPayload = line;

        if (_pauseLogCheck.Checked)
        {
            _logPausedQueue.Enqueue(full);
            return;
        }

        _log.Items.Add(full);
        _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
    }

    private void FlushLogPausedQueue()
    {
        if (InvokeRequired)
        {
            BeginInvoke(FlushLogPausedQueue);
            return;
        }

        while (_logPausedQueue.Count > 0)
            _log.Items.Add(_logPausedQueue.Dequeue());

        if (_log.Items.Count > 0)
            _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
    }

    private void TryRegisterRawKeyboard()
    {
        if (_rawKeyboardRegistered || !IsHandleCreated)
            return;

        var rid = new RAWINPUTDEVICE
        {
            usUsagePage = HID_USAGE_PAGE_GENERIC,
            usUsage = HID_USAGE_GENERIC_KEYBOARD,
            dwFlags = RIDEV_INPUTSINK,
            hwndTarget = Handle
        };

        if (RegisterRawInputDevices(ref rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
            _rawKeyboardRegistered = true;
        else
            AppendLine("Aviso: Raw Input teclado falhou (sem VK no log).");
    }

    private void UnregisterRawKeyboard()
    {
        if (!_rawKeyboardRegistered)
            return;

        var rid = new RAWINPUTDEVICE
        {
            usUsagePage = HID_USAGE_PAGE_GENERIC,
            usUsage = HID_USAGE_GENERIC_KEYBOARD,
            dwFlags = RIDEV_REMOVE,
            hwndTarget = IntPtr.Zero
        };
        RegisterRawInputDevices(ref rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        _rawKeyboardRegistered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT && _rawKeyboardRegistered)
            HandleRawKeyboard(ref m);

        base.WndProc(ref m);
    }

    private void HandleRawKeyboard(ref Message m)
    {
        uint size = 0;
        GetRawInputData(m.LParam, RID_INPUT, IntPtr.Zero, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>());
        if (size == 0)
            return;

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(m.LParam, RID_INPUT, buffer, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>()) == uint.MaxValue)
                return;

            var hdr = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (hdr.dwType != RIM_TYPEKEYBOARD)
                return;

            var kbOffset = Marshal.SizeOf<RAWINPUTHEADER>();
            var kb = Marshal.PtrToStructure<RAWKEYBOARD>(IntPtr.Add(buffer, kbOffset));

            if ((kb.Flags & RI_KEY_BREAK) != 0)
                return;

            if (kb.VKey == 0)
                return;

            var name = VkToLabel(kb.VKey);
            var ext = FormatKeyExtPrefix(kb.Flags);
            AppendLine(
                $"VK {name} · VK 0x{kb.VKey:X2} · sc 0x{kb.MakeCode:X4} · ext {ext}",
                bypassDedupe: true);

            if (kb.VKey == 0xFF)
            {
                if (kb.MakeCode == 0x39)
                    PulseMenuL();
                else if (kb.MakeCode == 0x3A)
                    PulseMenuR();
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string FormatKeyExtPrefix(ushort flags)
    {
        var e0 = (flags & RI_KEY_E0) != 0;
        var e1 = (flags & RI_KEY_E1) != 0;
        if (e0 && e1)
            return "E0+E1";
        if (e1)
            return "E1";
        if (e0)
            return "E0";
        return "—";
    }

    private static string VkToLabel(ushort vk)
    {
        if (vk >= 0x30 && vk <= 0x39)
            return $"D{vk - 0x30}";
        if (vk >= 0x41 && vk <= 0x5A)
            return ((char)vk).ToString();

        var key = (Keys)vk;
        return key.ToString();
    }

    /// <summary>Item da lista de gatilhos com <see cref="Guid"/> para destaque visual ao disparar.</summary>
    private sealed class TriggerListRow(Guid triggerId, string display)
    {
        public Guid TriggerId => triggerId;
        public override string ToString() => display;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
}
