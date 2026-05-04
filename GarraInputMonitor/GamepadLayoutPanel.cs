using System.Drawing.Drawing2D;

namespace GarraInputMonitor;

/// <summary>Layout tipo Xbox 360 — proporções fixas, sem sobreposição.</summary>
public sealed class GamepadLayoutPanel : UserControl
{
    private XInput.XINPUT_GAMEPAD _gp;
    /// <summary>Extras OEM (não existem no XInput clássico) — ligue via HID/VK depois.</summary>
    private bool _menuL;
    private bool _menuR;
    private HidPanelExtras _hidExtras;

    private static readonly Color BackDrop = Color.FromArgb(0x14, 0x0f, 0x18);
    private static readonly Color ShellStroke = Color.FromArgb(0x70, 0x68, 0x78);
    private static readonly Color ShellFill = Color.FromArgb(0x1e, 0x18, 0x26);
    private static readonly Color Dim = Color.FromArgb(0x42, 0x3d, 0x4c);
    private static readonly Color LitOutline = Color.White;

    private static readonly Color AColor = Color.FromArgb(0x10, 0xa0, 0x28);
    private static readonly Color BColor = Color.FromArgb(0xc0, 0x20, 0x28);
    private static readonly Color XColor = Color.FromArgb(0x20, 0x70, 0xd8);
    private static readonly Color YColor = Color.FromArgb(0xe0, 0xb0, 0x10);

    public GamepadLayoutPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = BackDrop;
    }

    public void SetGamepadState(ref XInput.XINPUT_GAMEPAD gp)
        => SetGamepadState(ref gp, false, false, default);

    public void SetGamepadState(ref XInput.XINPUT_GAMEPAD gp, bool menuL, bool menuR, HidPanelExtras hidExtras = default)
    {
        _gp = gp;
        _menuL = menuL;
        _menuR = menuR;
        _hidExtras = hidExtras;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        float W = ClientSize.Width;
        float H = ClientSize.Height;
        if (W < 80 || H < 80)
            return;

        float u = Math.Min(W, H);
        float pad = u * 0.035f;
        float footerH = Math.Max(22f, u * 0.06f);

        // Faixa superior: gatilhos + bumpers em coluna (como referência Xbox)
        float shoulderColW = W * 0.14f;
        float trigH = H * 0.085f;
        float bumpH = H * 0.052f;
        float gapTb = u * 0.012f;

        float ltLeft = pad + W * 0.02f;
        float rtLeft = W - pad - W * 0.02f - shoulderColW;

        var ltRect = new RectangleF(ltLeft, pad, shoulderColW, trigH);
        var lbRect = new RectangleF(ltLeft, ltRect.Bottom + gapTb, shoulderColW, bumpH);
        var rtRect = new RectangleF(rtLeft, pad, shoulderColW, trigH);
        var rbRect = new RectangleF(rtLeft, rtRect.Bottom + gapTb, shoulderColW, bumpH);

        // Corpo principal (abaixo dos bumpers)
        float bodyTop = rbRect.Bottom + pad * 0.75f;
        float bodyH = H - bodyTop - footerH - pad;
        float bodyW = W - 2 * pad;
        var body = new RectangleF(pad, bodyTop, bodyW, bodyH);

        ushort b = _gp.wButtons;

        using (var path = RoundedRect(body, u * 0.035f))
        {
            using var fill = new SolidBrush(ShellFill);
            using var stroke = new Pen(ShellStroke, 1.8f);
            g.FillPath(fill, path);
            g.DrawPath(stroke, path);
        }

        DrawTriggerBox(g, ltRect, _gp.bLeftTrigger, true, _hidExtras.LtDigital);
        DrawTriggerBox(g, rtRect, _gp.bRightTrigger, false, _hidExtras.RtDigital);
        DrawShoulder(g, "LB", lbRect, (b & XInput.GAMEPAD_LEFT_SHOULDER) != 0);
        DrawShoulder(g, "RB", rbRect, (b & XInput.GAMEPAD_RIGHT_SHOULDER) != 0);

        // Raios: tudo relativo ao retângulo `body`
        float bx = body.X;
        float by = body.Y;
        float bw = body.Width;
        float bh = body.Height;

        // Back / Start — faixa superior central, afastada do cluster ABXY
        float centerBtnW = bw * 0.11f;
        float centerBtnH = bh * 0.07f;
        float centerY = by + bh * 0.10f;
        float mid = bx + bw / 2;
        float gapCenter = centerBtnW * 0.35f;
        var backR = new RectangleF(mid - centerBtnW - gapCenter / 2, centerY, centerBtnW, centerBtnH);
        var startR = new RectangleF(mid + gapCenter / 2, centerY, centerBtnW, centerBtnH);
        DrawCenterButton(g, "Back", backR, (b & XInput.GAMEPAD_BACK) != 0);
        DrawCenterButton(g, "Start", startR, (b & XInput.GAMEPAD_START) != 0);

        float gapMenuExtra = bh * 0.022f;
        float menuExtraH = Math.Min(centerBtnH * 0.92f, bh * 0.065f);
        var menuLR = new RectangleF(backR.X, backR.Bottom + gapMenuExtra, backR.Width, menuExtraH);
        var menuRR = new RectangleF(startR.X, startR.Bottom + gapMenuExtra, startR.Width, menuExtraH);
        DrawAuxPill(g, "Guia L", menuLR, _menuL);
        DrawAuxPill(g, "Guia R", menuRR, _menuR);

        float gapMacro = bh * 0.018f;
        var macroLR = new RectangleF(menuLR.X, menuLR.Bottom + gapMacro, menuLR.Width, menuExtraH);
        var macroRR = new RectangleF(menuRR.X, menuRR.Bottom + gapMacro, menuRR.Width, menuExtraH);
        DrawAuxPill(g, "Macro L", macroLR, _hidExtras.MacroL);
        DrawAuxPill(g, "Macro R", macroRR, _hidExtras.MacroR);

        // Analógicos — mais baixos, simétricos
        float stickR = u * 0.095f;
        var leftStick = new PointF(bx + bw * 0.15f, by + bh * 0.15f);
        var rightStick = new PointF(bx + bw * 0.8f, by + bh * 0.45f);
        bool lsPress = (b & XInput.GAMEPAD_LEFT_THUMB) != 0;
        bool rsPress = (b & XInput.GAMEPAD_RIGHT_THUMB) != 0;
        DrawStick(g, leftStick, stickR, _gp.sThumbLX, _gp.sThumbLY, lsPress);
        DrawStick(g, rightStick, stickR, _gp.sThumbRX, _gp.sThumbRY, rsPress);

        float pillGap = u * 0.022f;
        float pillH = bh * 0.055f;
        float pillW = stickR * 2.15f;
        var lsPill = new RectangleF(leftStick.X - pillW / 2f, leftStick.Y + stickR + pillGap, pillW, pillH);
        var rsPill = new RectangleF(rightStick.X - pillW / 2f, rightStick.Y + stickR + pillGap, pillW, pillH);
        DrawAuxPill(g, "LS", lsPill, lsPress);
        DrawAuxPill(g, "RS", rsPill, rsPress);

        // D-pad — cruz clássica com centro vazio
        var dpadCenter = new PointF(bx + bw * 0.15f, by + bh * 0.45f);
        float arm = u * 0.034f;
        float thick = u * 0.028f;
        DrawDpadCross(g, dpadCenter, arm, thick, b);

        // ABXY — menores; off ≥ r√2 para não sobrepor
        float faceR = u * 0.04f;
        float off = faceR * 1.55f;
        var faceCenter = new PointF(bx + bw * 0.8f, by + bh * 0.17f);
        DrawFaceCluster(g, faceCenter, faceR, off, b);

        using var hintFont = new Font(FontFamily.GenericSansSerif, Math.Max(7.5f, u * 0.028f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var hintBrush = new SolidBrush(Color.FromArgb(130, 125, 135));
        const string hint = "Estado via XInput · índice 0";
        var hs = g.MeasureString(hint, hintFont);
        g.DrawString(hint, hintFont, hintBrush, (W - hs.Width) / 2f, H - footerH + (footerH - hs.Height) / 2f);
    }

    /// <summary>Desenha LT/RT: digital acende o fundo do retângulo; analógico mostra barra vertical no centro.</summary>
    /// <param name="digital">Bit digital no HID (byte 6).</param>
    private static void DrawTriggerBox(Graphics g, RectangleF rect, byte value, bool left, bool digital)
    {
        const float edge = 2.5f;
        var inner = new RectangleF(rect.X + edge, rect.Y + edge, rect.Width - 2 * edge, rect.Height - 2 * edge);

        using var outline = new Pen(Dim, 2f);
        g.DrawRectangle(outline, rect.X, rect.Y, rect.Width, rect.Height);

        if (digital)
        {
            using var shell = new SolidBrush(Color.FromArgb(150, 78, 92, 125));
            g.FillRectangle(shell, inner);
        }
        else
        {
            using var track = new SolidBrush(Color.FromArgb(100, 32, 30, 42));
            g.FillRectangle(track, inner);
        }

        float t = value / 255f;
        float barW = Math.Max(4f, inner.Width * 0.32f);
        float cx = inner.X + (inner.Width - barW) * 0.5f;
        float barH = inner.Height * t;
        if (barH < 1f && t > 0.002f)
            barH = 1f;
        var barRect = new RectangleF(cx, inner.Bottom - barH, barW, barH);
        var barColor = Color.FromArgb(255, 110 + (int)(90 * t), 200, 255);
        using var barBr = new SolidBrush(barColor);
        if (t > 0.003f)
            g.FillRectangle(barBr, barRect);

        using var f = new Font(FontFamily.GenericSansSerif, Math.Max(8f, rect.Height * 0.18f), FontStyle.Bold);
        var tag = left ? "LT" : "RT";
        g.DrawString(tag, f, Brushes.White, rect.X + 5, rect.Y + 4);
    }

    private static void DrawShoulder(Graphics g, string label, RectangleF r, bool pressed)
    {
        using var path = RoundedRect(r, 5f);
        using var fill = new SolidBrush(pressed ? Color.FromArgb(95, 88, 110) : Dim);
        using var pen = new Pen(pressed ? LitOutline : ShellStroke, pressed ? 2f : 1.2f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
        using var font = new Font(FontFamily.GenericSansSerif, 9f, FontStyle.Bold);
        var sz = g.MeasureString(label, font);
        g.DrawString(label, font, Brushes.White, r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
    }

    private static void DrawStick(Graphics g, PointF c, float radius, short x, short y, bool click)
    {
        float nx = x / 32768f;
        float ny = -y / 32768f;
        nx = Math.Clamp(nx, -1f, 1f);
        ny = Math.Clamp(ny, -1f, 1f);

        using var ring = new Pen(click ? LitOutline : Dim, click ? 2.2f : 1.8f);
        g.DrawEllipse(ring, c.X - radius, c.Y - radius, radius * 2, radius * 2);

        float dotR = radius * 0.2f;
        float cx = c.X + nx * (radius - dotR - 3);
        float cy = c.Y + ny * (radius - dotR - 3);
        using var dot = new SolidBrush(click ? Color.White : Color.FromArgb(210, 210, 218));
        g.FillEllipse(dot, cx - dotR, cy - dotR, dotR * 2, dotR * 2);
    }

    /// <summary>Cruz + com buraco central (como D-pad físico).</summary>
    private static void DrawDpadCross(Graphics g, PointF c, float arm, float thick, ushort b)
    {
        bool u = (b & XInput.GAMEPAD_DPAD_UP) != 0;
        bool d = (b & XInput.GAMEPAD_DPAD_DOWN) != 0;
        bool le = (b & XInput.GAMEPAD_DPAD_LEFT) != 0;
        bool ri = (b & XInput.GAMEPAD_DPAD_RIGHT) != 0;

        float hole = thick * 1.05f;
        float hh = hole / 2f;

        DpadArm(g, new RectangleF(c.X - thick / 2f, c.Y - hh - arm, thick, arm), u);
        DpadArm(g, new RectangleF(c.X - thick / 2f, c.Y + hh, thick, arm), d);
        DpadArm(g, new RectangleF(c.X - hh - arm, c.Y - thick / 2f, arm, thick), le);
        DpadArm(g, new RectangleF(c.X + hh, c.Y - thick / 2f, arm, thick), ri);
    }

    private static void DpadArm(Graphics g, RectangleF r, bool lit)
    {
        using var path = RoundedRect(r, 3f);
        using var fill = new SolidBrush(lit ? Color.FromArgb(105, 98, 118) : Dim);
        using var pen = new Pen(lit ? LitOutline : ShellStroke, lit ? 1.8f : 1.2f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
    }

    private static void DrawFaceCluster(Graphics g, PointF c, float r, float off, ushort b)
    {
        DrawFace(g, "Y", new PointF(c.X, c.Y - off), r, YColor, (b & XInput.GAMEPAD_Y) != 0);
        DrawFace(g, "B", new PointF(c.X + off, c.Y), r, BColor, (b & XInput.GAMEPAD_B) != 0);
        DrawFace(g, "A", new PointF(c.X, c.Y + off), r, AColor, (b & XInput.GAMEPAD_A) != 0);
        DrawFace(g, "X", new PointF(c.X - off, c.Y), r, XColor, (b & XInput.GAMEPAD_X) != 0);
    }

    private static void DrawFace(Graphics g, string letter, PointF c, float rad, Color baseColor, bool pressed)
    {
        var dimC = Color.FromArgb(
            Math.Min(255, baseColor.R / 3 + 18),
            Math.Min(255, baseColor.G / 3 + 18),
            Math.Min(255, baseColor.B / 3 + 18));
        using var fill = new SolidBrush(pressed
            ? Color.FromArgb(255, Math.Min(255, baseColor.R + 35), Math.Min(255, baseColor.G + 35), Math.Min(255, baseColor.B + 35))
            : dimC);
        using var pen = new Pen(pressed ? LitOutline : Color.FromArgb(140, baseColor), pressed ? 2f : 1.4f);
        g.FillEllipse(fill, c.X - rad, c.Y - rad, rad * 2, rad * 2);
        g.DrawEllipse(pen, c.X - rad, c.Y - rad, rad * 2, rad * 2);
        using var font = new Font(FontFamily.GenericSansSerif, Math.Max(7f, rad * 0.88f), FontStyle.Bold);
        var sz = g.MeasureString(letter, font);
        using var tb = new SolidBrush(pressed ? Color.White : Color.FromArgb(235, 235, 242));
        g.DrawString(letter, font, tb, c.X - sz.Width / 2, c.Y - sz.Height / 2);
    }

    private static void DrawCenterButton(Graphics g, string label, RectangleF r, bool pressed)
    {
        using var path = RoundedRect(r, Math.Min(r.Height * 0.35f, 8f));
        using var fill = new SolidBrush(pressed ? Color.FromArgb(88, 82, 102) : Dim);
        using var pen = new Pen(pressed ? LitOutline : ShellStroke, pressed ? 1.8f : 1.2f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
        using var font = new Font(FontFamily.GenericSansSerif, Math.Max(6.5f, r.Height * 0.38f), FontStyle.Regular);
        var sz = g.MeasureString(label, font);
        g.DrawString(label, font, Brushes.White, r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
    }

    /// <summary>Pills LS/RS e Guia L/R (mesmo estilo, fonte compacta).</summary>
    private static void DrawAuxPill(Graphics g, string label, RectangleF r, bool pressed)
    {
        float rad = Math.Min(r.Height * 0.4f, 7f);
        using var path = RoundedRect(r, rad);
        using var fill = new SolidBrush(pressed ? Color.FromArgb(92, 86, 108) : Dim);
        using var pen = new Pen(pressed ? LitOutline : ShellStroke, pressed ? 1.8f : 1.2f);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
        using var font = new Font(FontFamily.GenericSansSerif, Math.Max(6f, r.Height * 0.34f), FontStyle.Bold, GraphicsUnit.Pixel);
        var sz = g.MeasureString(label, font);
        g.DrawString(label, font, Brushes.White, r.X + (r.Width - sz.Width) / 2, r.Y + (r.Height - sz.Height) / 2);
    }

    private static GraphicsPath RoundedRect(RectangleF b, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(b.Width, b.Height) * 0.9f);
        path.AddArc(b.X, b.Y, d, d, 180, 90);
        path.AddArc(b.Right - d, b.Y, d, d, 270, 90);
        path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
        path.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
