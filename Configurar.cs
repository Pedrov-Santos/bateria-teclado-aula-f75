// Janela de configurações do AULA F75. As mudanças só vão para o teclado em "Aplicar no teclado".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

static class Ui
{
    public static bool Light;
    public static float K = 1;
    public static Color Back { get { return Light ? Color.FromArgb(248, 249, 251) : Color.FromArgb(32, 34, 38); } }
    public static Color Field { get { return Light ? Color.White : Color.FromArgb(46, 49, 55); } }
    public static Color Ink { get { return Light ? Color.FromArgb(28, 30, 34) : Color.FromArgb(240, 242, 245); } }
    public static Color Soft { get { return Light ? Color.FromArgb(92, 97, 105) : Color.FromArgb(165, 171, 180); } }
    public static Color Line { get { return Light ? Color.FromArgb(190, 195, 203) : Color.FromArgb(84, 89, 98); } }
    public static Color Accent { get { return Light ? Color.FromArgb(22, 128, 72) : Color.FromArgb(72, 207, 130); } }
    public static Color OnAccent { get { return Light ? Color.White : Color.FromArgb(14, 32, 22); } }
    public static int S(float v) { return (int)Math.Round(v * K); }

    public static T At<T>(Control parent, T c, float x, float y, float w, float h) where T : Control
    {
        c.SetBounds(S(x), S(y), S(w), S(h)); c.ForeColor = Ink; c.Font = new Font("Segoe UI", 9.5f);
        parent.Controls.Add(c);
        return c;
    }
    public static Label Text(Control p, string t, float x, float y, float w) { return Text(p, t, x, y, w, 22); }
    public static Label Text(Control p, string t, float x, float y, float w, float h) { return At(p, new Label { Text = t }, x, y, w, h); }
    public static Label Hint(Control p, string t, float x, float y, float w, float h) { Label l = Text(p, t, x, y, w, h); l.ForeColor = Soft; return l; }
    public static Button Button(Control p, string t, float x, float y, float w, EventHandler click)
    {
        Button b = At(p, (Button)new FlatButton { Text = t, FlatStyle = FlatStyle.Flat }, x, y, w, 32);
        b.BackColor = Field; b.FlatAppearance.BorderColor = Line; b.Click += click;
        return b;
    }
    public static ComboBox Combo(Control p, float x, float y, float w, params object[] items)
    {
        ComboBox c = At(p, (ComboBox)new FlatCombo(), x, y, w, 26);
        c.BackColor = Field; c.Items.AddRange(items);
        return c;
    }
    public static CheckBox Check(Control p, string t, float x, float y, float w) { return At(p, new CheckBox { Text = t }, x, y, w, 24); }
    public static TrackBar Track(Control p, float x, float y, float w, int max)
    { return At(p, new TrackBar { Minimum = 0, Maximum = max, LargeChange = 1, AutoSize = false, BackColor = Back }, x, y, w, 34); }
}

// Botão e lista padrão do Windows ficam ilegíveis no tema escuro; estes desenham o próprio texto.
class FlatButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Enabled) return;
        using (var b = new SolidBrush(Ui.Back)) e.Graphics.FillRectangle(b, ClientRectangle);
        using (var p = new Pen(Ui.Line)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Ui.Soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

sealed class FlatCombo : ComboBox
{
    public FlatCombo() { DropDownStyle = ComboBoxStyle.DropDownList; FlatStyle = FlatStyle.Flat; DrawMode = DrawMode.OwnerDrawFixed; MaxDropDownItems = 18; }

    void Draw(Graphics g, Rectangle r, int item, bool hot)
    {
        using (var b = new SolidBrush(hot ? Ui.Accent : Ui.Field)) g.FillRectangle(b, r);
        if (item >= 0) TextRenderer.DrawText(g, GetItemText(Items[item]), Font, r, hot ? Ui.OnAccent : Enabled ? Ui.Ink : Ui.Soft, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }
    protected override void OnDrawItem(DrawItemEventArgs e) { Draw(e.Graphics, e.Bounds, e.Index, (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0); }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x0F) return;   // WM_PAINT: cobre o desenho do Windows
        using (Graphics g = CreateGraphics())
        {
            Draw(g, ClientRectangle, SelectedIndex, false);
            using (var p = new Pen(Focused ? Ui.Accent : Ui.Line)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            float x = Width - Ui.S(16), y = Height / 2f - Ui.S(2), d = Ui.S(4);
            using (var p = new Pen(Ui.Soft, 1.5f * Ui.K)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawLines(p, new[] { new PointF(x - d, y), new PointF(x, y + d), new PointF(x + d, y) }); }
        }
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

// Desenho do teclado: serve para pintar cores e para escolher teclas.
sealed class KeyboardView : Control
{
    public Func<int, Color> Fill; public Func<int, string> Caption; public Func<int, bool> Changed;
    public event Action<int> KeyPicked;
    public int Selected = -1; public bool Drag;
    int last = -1;

    public KeyboardView() { DoubleBuffered = true; AccessibleName = "Desenho do teclado"; }

    RectangleF Rect(KeyPos k)
    {
        float u = Math.Min(Width / 16.25f, Height / 6.25f), g = 2 * Ui.K;
        return new RectangleF(k.X * u + g, k.Y * u + g, k.W * u - 2 * g, u - 2 * g);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
        using (var font = new Font("Segoe UI", 8f))
            foreach (KeyPos k in KeyMap.Keys)
            {
                RectangleF r = Rect(k); Color fill = Fill(k.Index);
                using (var path = Round(r, 5 * Ui.K)) using (var b = new SolidBrush(fill))
                {
                    g.FillPath(b, path);
                    bool sel = k.Index == Selected, changed = Changed != null && Changed(k.Index);
                    using (var p = new Pen(sel || changed ? Ui.Accent : Ui.Line, sel ? 3 * Ui.K : Ui.K)) g.DrawPath(p, path);
                }
                bool dark = fill.R * .3 + fill.G * .59 + fill.B * .11 < 140;
                using (var b = new SolidBrush(dark ? Color.White : Color.FromArgb(24, 26, 30)))
                    g.DrawString(Caption == null ? k.Label : Caption(k.Index) ?? k.Label, font, b, r, f);
            }
    }

    static GraphicsPath Round(RectangleF r, float d)
    {
        var p = new GraphicsPath(); d *= 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }

    void Pick(Point at)
    {
        foreach (KeyPos k in KeyMap.Keys)
            if (Rect(k).Contains(at)) { if (k.Index != last) { last = k.Index; if (KeyPicked != null) KeyPicked(k.Index); } return; }
    }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); last = -1; Pick(e.Location); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Drag && e.Button == MouseButtons.Left) Pick(e.Location); }
}

// Fileira de cores; a última pode ser "colorido".
sealed class SwatchBar : Control
{
    public bool Locked;   // mostra as cores, mas não deixa escolher
    public Color[] Colors = new Color[0]; public bool Rainbow; public int Selected;
    public event Action Picked;
    int Count { get { return Colors.Length + (Rainbow ? 1 : 0); } }

    public SwatchBar() { DoubleBuffered = true; SetStyle(ControlStyles.Selectable, true); TabStop = true; AccessibleName = "Cores"; }

    protected override void OnPaint(PaintEventArgs e)
    {
        int c = Height; Graphics g = e.Graphics;
        for (int i = 0; i < Count; i++)
        {
            var r = new Rectangle(i * c + 4, 4, c - 9, c - 9);
            if (i < Colors.Length) using (var b = new SolidBrush(Enabled ? Colors[i] : Ui.Line)) g.FillRectangle(b, r);
            else using (var b = new LinearGradientBrush(r, Color.Red, Color.Blue, 0f))
            {
                b.InterpolationColors = new ColorBlend { Colors = new[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta }, Positions = new[] { 0, .2f, .4f, .6f, .8f, 1 } };
                g.FillRectangle(b, r);
            }
            using (var p = new Pen(i == Selected && Enabled ? Ui.Ink : Ui.Line, i == Selected && Enabled ? 2 * Ui.K : 1)) g.DrawRectangle(p, i == Selected ? Rectangle.Inflate(r, 3, 3) : r);
        }
        if (Focused) ControlPaint.DrawFocusRectangle(g, new Rectangle(0, 0, Count * c, c));
    }
    void Select(int i) { if (Locked || i < 0 || i >= Count) return; Selected = i; Invalidate(); if (Picked != null) Picked(); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); Select(e.X / Height); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Left) Select(Selected - 1); if (e.KeyCode == Keys.Right) Select(Selected + 1); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
}

sealed class SettingsForm : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    Settings saved, edit, original;   // no teclado; em edição; primeiro backup
    bool busy, writing, filling, viewing;   // viewing: só consulta, sem o cabo
    bool online, wasOnCable; DateTime retryAt = DateTime.MinValue;
    readonly string folder;
    readonly List<Panel> pages = new List<Panel>(); readonly List<RadioButton> nav = new List<RadioButton>();
    readonly Label status; readonly Button apply, undo;
    readonly System.Windows.Forms.Timer search = new System.Windows.Forms.Timer { Interval = 1500 };
    Label guide; readonly BatteryView battery; readonly Label batteryText, batteryHint;

    ComboBox effect, side, layer, category, action, sleep, knob, system, debounce;
    TrackBar brightness, speed; Label brightnessText, speedText, keyTitle;
    SwatchBar palette, brush; Button editColor, assign, keyDefault;
    KeyboardView paint, map; CheckBox winLock; readonly CheckBox[] mods = new CheckBox[4];

    static readonly int[] SleepUnits = { 0, 1, 2, 3, 4, 6, 8, 10, 20, 30, 40 };

    public SettingsForm(string backupFolder)
    {
        folder = backupFolder;
        Ui.Light = Theme.Light("AppsUseLightTheme");
        using (Graphics g = CreateGraphics()) Ui.K = g.DpiX / 96f;
        Text = "Configurar teclado AULA F75";
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen; BackColor = Ui.Back; ForeColor = Ui.Ink;
        ClientSize = new Size(Ui.S(732), Ui.S(590));
        int dark = Ui.Light ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, 4);

        BuildLight(Page("Iluminação")); BuildColors(Page("Cores por tecla")); BuildKeys(Page("Teclas"));
        BuildDevice(Page("Aparelho"));
        batteryText = Ui.Text(this, "", 24, 508, 684);
        status = Ui.Hint(this, "", 24, 540, 380, 40);
        undo = Ui.Button(this, "Descartar", 424, 542, 100, delegate { if (viewing) LoadFromRadio(); else { edit = saved.Clone(); Fill(); } });
        apply = Ui.Button(this, "Aplicar no teclado", 532, 542, 176, delegate { Apply(); });
        apply.BackColor = Ui.Accent; apply.ForeColor = Ui.OnAccent; apply.FlatAppearance.BorderColor = Ui.Accent;
        guide = Ui.Text(this, "Procurando o teclado. No 2.4G, aperte uma tecla para acordá-lo.\n\nPelo 2.4G dá para ver as configurações. Para mudar, use o cabo:\n\n1. Conecte o cabo ao teclado e ao computador.\n2. Mude a chave do teclado de 2.4G para o modo USB (cabo).", 24, 90, 684, 240);
        guide.Font = new Font("Segoe UI", 11f);
        battery = Ui.At(this, new BatteryView { Light = Ui.Light, BackColor = Ui.Back }, 24, 316, 320, 184);
        batteryHint = Ui.Hint(this, "Sem abrir o app: com a chave em 2.4G, segure Fn + B. As teclas de 1 a 0 acendem em verde, cada uma vale 10% de bateria.", 372, 372, 330, 70);
        search.Tick += delegate { FollowKeyboard(); };
        FormClosed += delegate { search.Dispose(); };
        search.Start();
        nav[0].Checked = true;
        UpdateState();
    }

    Panel Page(string name)
    {
        var p = new Panel { Bounds = new Rectangle(0, Ui.S(60), Ui.S(732), Ui.S(440)), Visible = false, Enabled = false };
        Controls.Add(p); pages.Add(p);
        RadioButton r = Ui.At(this, new RadioButton { Text = name, Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleCenter }, 24 + 172 * nav.Count, 14, 168, 34);
        r.BackColor = Ui.Field; r.FlatAppearance.BorderColor = Ui.Line; r.FlatAppearance.CheckedBackColor = Ui.Accent;
        r.CheckedChanged += delegate { p.Visible = r.Checked && edit != null; r.ForeColor = r.Checked ? Ui.OnAccent : Ui.Ink; };
        nav.Add(r);
        return p;
    }

    // ---------- Iluminação ----------
    int Fx { get { return ((LightBlock.Fx)effect.SelectedItem).Id; } }

    void BuildLight(Panel p)
    {
        Ui.Text(p, "Efeito", 24, 18, 140); effect = Ui.Combo(p, 180, 14, 260, LightBlock.Effects);
        Ui.Text(p, "Brilho", 24, 66, 140); brightness = Ui.Track(p, 172, 62, 276, 9); brightnessText = Ui.Hint(p, "", 460, 66, 120, 22);
        Ui.Text(p, "Velocidade", 24, 114, 140); speed = Ui.Track(p, 172, 110, 276, 4); speedText = Ui.Hint(p, "", 460, 114, 120, 22);
        Ui.Text(p, "Cor", 24, 164, 140);
        palette = Ui.At(p, new SwatchBar { Rainbow = true }, 176, 156, 300, 36);
        editColor = Ui.Button(p, "Mudar esta cor…", 490, 158, 140, delegate { EditPalette(); });
        Ui.Text(p, "Luz lateral", 24, 224, 140); side = Ui.Combo(p, 180, 220, 260, "Apagada", "Preenchimento", "Respiração", "Fixa");
        Ui.Hint(p, "Cada efeito guarda o próprio brilho, velocidade e cor. A última opção de cor é o modo colorido.", 24, 276, 660, 40);
        effect.SelectedIndexChanged += delegate { if (!filling) { edit.Light[LightBlock.Effect] = (byte)Fx; Fill(); } };
        brightness.ValueChanged += delegate { if (!filling) { LightBlock.SetBrightness(edit.Light, Fx, brightness.Value); Fill(); } };
        speed.ValueChanged += delegate { if (!filling) { LightBlock.SetSpeed(edit.Light, Fx, speed.Value); Fill(); } };
        palette.Picked += delegate { LightBlock.SetColor(edit.Light, Fx, palette.Selected); Fill(); };
        side.SelectedIndexChanged += delegate { Set(LightBlock.Side, side.SelectedIndex); };
    }

    void Set(int offset, int value) { if (!filling && value >= 0) { edit.Light[offset] = (byte)value; Fill(); } }

    void EditPalette()
    {
        int o = (Fx * 7 + palette.Selected) * 3; Color c;
        if (palette.Selected >= 7 || !AskColor(palette.Colors[palette.Selected], out c)) return;
        edit.Palette[o] = c.R; edit.Palette[o + 1] = c.G; edit.Palette[o + 2] = c.B; Fill();
    }

    bool AskColor(Color start, out Color c)
    {
        using (var d = new ColorDialog { Color = start, FullOpen = true })
        { bool ok = d.ShowDialog(this) == DialogResult.OK; c = d.Color; return ok; }
    }

    // ---------- Cores por tecla ----------
    void BuildColors(Panel p)
    {
        paint = Ui.At(p, new KeyboardView { Drag = true }, 24, 4, 684, 263);
        paint.Fill = i => i == KeyMap.KnobIndex || edit == null ? Ui.Field : Color.FromArgb(edit.Colors[i], edit.Colors[126 + i], edit.Colors[252 + i]);
        paint.KeyPicked += i => { if (edit != null) { PaintKey(i); UsePerKey(); } };
        Ui.Text(p, "Pintar com", 24, 290, 90);
        brush = Ui.At(p, new SwatchBar(), 116, 282, 330, 36);
        brush.Colors = new[] { Color.Red, Color.Orange, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.White, Color.Black };
        Ui.Button(p, "Outra cor…", 460, 284, 110, delegate { Color c; if (AskColor(brush.Colors[brush.Selected], out c)) { brush.Colors[brush.Selected] = c; brush.Invalidate(); } });
        Ui.Button(p, "Pintar tudo", 580, 284, 128, delegate { foreach (KeyPos k in KeyMap.Keys) PaintKey(k.Index); UsePerKey(); });
        Ui.Hint(p, "Clique numa tecla ou arraste para pintar várias. Preto apaga a tecla. Pintar ativa o efeito \"Cores por tecla\"; o brilho dele fica em Iluminação.", 24, 336, 684, 44);
    }

    void PaintKey(int i)
    {
        if (i == KeyMap.KnobIndex) return;
        Color c = brush.Colors[brush.Selected];
        edit.Colors[i] = c.R; edit.Colors[126 + i] = c.G; edit.Colors[252 + i] = c.B;
    }
    void UsePerKey() { edit.Light[LightBlock.Effect] = LightBlock.PerKey; Fill(); }

    // ---------- Teclas ----------
    static readonly string[] Categories = { "Tecla ou atalho", "Mídia e atalhos do Windows", "Mouse", "Função do teclado" };

    void BuildKeys(Panel p)
    {
        map = Ui.At(p, new KeyboardView(), 24, 4, 684, 263);
        map.Fill = i => i == map.Selected ? (Ui.Light ? Color.FromArgb(214, 240, 225) : Color.FromArgb(38, 74, 54)) : Ui.Field;
        map.Changed = i => edit != null && !F75.Same(Entry(i), KeyMap.Entry(original.Layers[layer.SelectedIndex], i));
        map.Caption = i => map.Changed(i) ? KeyAction.Describe(Entry(i)) : null;
        map.KeyPicked += i => { map.Selected = i; FillKey(true); };
        Ui.Text(p, "Camada", 24, 284, 70); layer = Ui.Combo(p, 100, 280, 210, "Normal", "Com Fn apertado"); layer.SelectedIndex = 0;
        layer.SelectedIndexChanged += delegate { if (!filling && edit != null) FillKey(true); };
        keyTitle = Ui.Text(p, "", 330, 284, 378);
        category = Ui.Combo(p, 24, 322, 226, Categories); action = Ui.Combo(p, 262, 322, 230);
        category.SelectedIndexChanged += delegate { FillActions(); };
        string[] m = { "Ctrl", "Shift", "Alt", "Win" };
        for (int i = 0; i < 4; i++) mods[i] = Ui.Check(p, m[i], 24 + 74 * i, 362, 72);
        assign = Ui.Button(p, "Atribuir", 508, 319, 96, delegate { AssignKey(); });
        keyDefault = Ui.Button(p, "Padrão", 612, 319, 96, delegate { KeyMap.Set(edit.Layers[layer.SelectedIndex], map.Selected, KeyMap.Entry(original.Layers[layer.SelectedIndex], map.Selected)); Fill(); FillKey(true); });
        Ui.Hint(p, "Teclas com borda verde foram alteradas. \"Padrão\" volta ao que a tecla fazia antes do app.", 24, 402, 684, 24);
    }

    byte[] Entry(int i) { return KeyMap.Entry(edit.Layers[layer.SelectedIndex], i); }

    bool Locked(int i)
    {
        if (layer.SelectedIndex == 1) return i == 53;
        return i == KeyMap.KnobIndex || original != null && KeyMap.Entry(original.Layers[0], i)[0] == 0x0D;
    }

    void FillKey(bool reset) { ShowKey(reset); LockIfViewing(); }

    void ShowKey(bool reset)
    {
        int i = map.Selected; bool ok = i >= 0 && !Locked(i);
        category.Enabled = action.Enabled = assign.Enabled = keyDefault.Enabled = ok;
        foreach (CheckBox m in mods) m.Enabled = ok;
        map.Invalidate();
        if (i < 0) { keyTitle.Text = "Clique numa tecla para mudar o que ela faz."; return; }
        string name = ""; foreach (KeyPos k in KeyMap.Keys) if (k.Index == i) name = k.Label;
        byte[] e = Entry(i);
        string does = KeyAction.Describe(e); if (layer.SelectedIndex == 1 && F75.Same(e, new byte[4])) does = "sem função";
        keyTitle.Text = i == KeyMap.KnobIndex && !ok ? "Botão: mude em Aparelho, \"Botão giratório\"." : !ok ? "Fn não pode ser alterada." : name + ": " + does;
        if (!reset || !ok) return;
        filling = true;
        bool fn = false; foreach (KeyAction a in KeyAction.Functions) if (a.Code[0] != 0 && F75.Same(a.Code, e)) fn = true;
        category.SelectedIndex = e[0] == 2 ? 1 : e[0] == 1 ? 2 : fn || F75.Same(e, new byte[4]) ? 3 : 0;
        filling = false;
        FillActions();
        if (e[0] == 0 && category.SelectedIndex == 0)
        {
            for (int j = 0; j < 4; j++) mods[j].Checked = (e[1] & 1 << j) != 0;
            Choose(new byte[] { 0, 0, 0, e[3] != 0 ? e[3] : e[2] });
        }
        else Choose(e);
    }

    void Choose(byte[] code) { foreach (object o in action.Items) { var a = o as KeyAction; if (a != null && F75.Same(a.Code, code)) { action.SelectedItem = o; return; } } }

    void FillActions()
    {
        if (filling) return;
        int c = category.SelectedIndex;
        action.Items.Clear();
        action.Items.AddRange(c == 0 ? KeyAction.KeyCodes : c == 1 ? KeyAction.MediaKeys : c == 2 ? KeyAction.Mouse : KeyAction.Functions);
        if (action.Items.Count > 0) action.SelectedIndex = c == 0 ? 1 : 0;
        foreach (CheckBox m in mods) { m.Visible = c == 0; m.Checked = false; }
        assign.Enabled = category.Enabled && action.Items.Count > 0;
    }

    void AssignKey()
    {
        var e = (byte[])((KeyAction)action.SelectedItem).Code.Clone();
        if (category.SelectedIndex == 0)
        {
            for (int i = 0; i < 4; i++) if (mods[i].Checked) e[1] |= (byte)(1 << i);
            if (F75.Same(e, new byte[4])) { keyTitle.Text = "Escolha uma tecla ou marque um modificador."; return; }
        }
        KeyMap.Set(edit.Layers[layer.SelectedIndex], map.Selected, e);
        Fill(); FillKey(false);
    }

    // ---------- Aparelho ----------
    void BuildDevice(Panel p)
    {
        Ui.Text(p, "Dormir após", 24, 18, 180); sleep = Ui.Combo(p, 210, 14, 230);
        foreach (int u in SleepUnits) sleep.Items.Add(u == 0 ? "Nunca (gasta bateria)" : u == 1 ? "30 segundos" : u == 2 ? "1 minuto" : u == 3 ? "1 minuto e meio" : u / 2 + " minutos");
        Ui.Text(p, "Botão giratório", 24, 60, 180); knob = Ui.Combo(p, 210, 56, 230, "Volume", "Iluminação");
        BuildTurn(p);
        Ui.Text(p, "Sistema", 24, 144, 180); system = Ui.Combo(p, 210, 140, 230, "Windows", "Android", "Mac");
        Ui.Text(p, "Filtro de toque duplo", 24, 186, 180); debounce = Ui.Combo(p, 210, 182, 230, "0 (mais rápido)", "1", "2", "3", "4 (mais filtro)");
        Ui.Hint(p, "Aumente se uma tecla sair repetida.", 454, 186, 254, 22);
        winLock = Ui.Check(p, "Bloquear a tecla Windows (para jogos)", 24, 222, 400);
        sleep.SelectedIndexChanged += delegate { if (sleep.SelectedIndex >= 0 && sleep.SelectedIndex < SleepUnits.Length) Set(LightBlock.Sleep, SleepUnits[sleep.SelectedIndex]); };
        knob.SelectedIndexChanged += delegate { Set(LightBlock.Knob, knob.SelectedIndex); };
        system.SelectedIndexChanged += delegate { Set(LightBlock.System, system.SelectedIndex); };
        debounce.SelectedIndexChanged += delegate { Set(LightBlock.Debounce, debounce.SelectedIndex); };
        winLock.CheckedChanged += delegate { Set(LightBlock.WinLock, winLock.Checked ? 1 : 0); };

        Ui.Text(p, "Cópia de segurança", 24, 266, 300);
        Ui.Button(p, "Salvar em arquivo…", 24, 294, 200, delegate { SaveFile(); });
        Ui.Button(p, "Carregar arquivo…", 236, 294, 200, delegate { LoadFile(); });
        Ui.Button(p, "Voltar ao original", 448, 294, 200, delegate { edit = original.Clone(); Fill(); });
        Ui.Hint(p, "\"Voltar ao original\" recupera tudo como estava na primeira vez que o app leu este teclado. Nada muda no teclado até você clicar em \"Aplicar no teclado\".", 24, 338, 684, 44);
    }

    // ---------- Giro do botão: escolha do app, vale na hora e não vai para o teclado ----------
    public KnobChoice Turn = new KnobChoice(); public event Action TurnChanged;
    ComboBox turn; KeyBox turnLeft, turnRight; Label turnHint, knobHint;

    void BuildTurn(Panel p)
    {
        Ui.Text(p, "Giro, com o app aberto", 24, 102, 184);
        turn = Ui.Combo(p, 210, 98, 230, "Volume (normal)", "Rolar a página", "Rolar para os lados", "Zoom", "Trocar de faixa", "Teclas à escolha");
        turnLeft = Ui.At(p, new KeyBox { AccessibleName = "Tecla do giro para a esquerda" }, 454, 98, 122, 26);
        turnRight = Ui.At(p, new KeyBox { AccessibleName = "Tecla do giro para a direita" }, 586, 98, 122, 26);
        foreach (KeyBox b in new[] { turnLeft, turnRight }) { b.BackColor = Ui.Field; b.Picked += ChangeTurn; }
        turnHint = Ui.Hint(p, "Vale na hora, não precisa aplicar. Muda também as teclas de volume deste teclado.", 454, 94, 254, 38);
        knobHint = Ui.Hint(p, "", 454, 52, 254, 38);
        turn.SelectedIndexChanged += delegate { ChangeTurn(); };
        turn.Tag = turnLeft.Tag = turnRight.Tag = "app";   // continuam livres na consulta pelo 2.4G
    }

    void ChangeTurn()
    {
        if (filling) return;
        Turn = new KnobChoice { Action = (KnobAction)turn.SelectedIndex, Left = turnLeft.Value, Right = turnRight.Value };
        FillTurn();
        if (TurnChanged != null) TurnChanged();
    }

    void FillTurn()
    {
        bool was = filling; filling = true;
        turn.SelectedIndex = (int)Turn.Action; turnLeft.Set(Turn.Left); turnRight.Set(Turn.Right);
        filling = was;
        bool keys = Turn.Action == KnobAction.Keys, on = Turn.Action != KnobAction.Keyboard;
        turnLeft.Visible = turnRight.Visible = keys; turnHint.Visible = on && !keys;
        knobHint.Text = on && edit.Light[LightBlock.Knob] != 0 ? "O giro abaixo só funciona com esta opção em Volume." : keys ? "Clique num campo abaixo e aperte a tecla: giro à esquerda e à direita." : "";
    }

    void SaveFile()
    {
        using (var d = new SaveFileDialog { Filter = "Backup do teclado (*.f75)|*.f75", FileName = "teclado " + DateTime.Now.ToString("yyyy-MM-dd") + ".f75" })
            if (d.ShowDialog(this) == DialogResult.OK) Try(() => { edit.Save(d.FileName); status.Text = "Backup salvo."; });
    }
    void LoadFile()
    {
        using (var d = new OpenFileDialog { Filter = "Backup do teclado (*.f75)|*.f75", InitialDirectory = folder })
            if (d.ShowDialog(this) == DialogResult.OK) Try(() => { edit = Settings.Load(d.FileName); Fill(); });
    }
    void Try(Action a)
    {
        try { a(); }
        catch (Exception e) { if (!(e is KeyboardException || e is IOException || e is UnauthorizedAccessException)) throw; MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    // ---------- Estado ----------
    public void Show(Settings s, Settings first)
    {
        saved = s; edit = s.Clone(); original = first; viewing = s.FromRadio;
        foreach (Panel p in pages) foreach (Control c in p.Controls) c.Enabled = true;   // Fill trava de novo o que for preciso
        Fill();
    }

    // Na consulta, só dá para clicar nas teclas e trocar a camada mostrada.
    void LockIfViewing()
    {
        palette.Locked = viewing; winLock.AutoCheck = !viewing;
        if (!viewing) return;
        foreach (Panel p in pages) foreach (Control c in p.Controls) if (!(c is Label) && c != map && c != layer && c != palette && c != winLock && (string)c.Tag != "app") c.Enabled = false;
    }

    // Com o cabo, lê para editar. Sem ele, mostra o que veio do 2.4G ou a última leitura, só para consulta.
    void FollowKeyboard()
    {
        if (busy) return;
        bool cable = F75.OnCable();
        if (cable != wasOnCable) { wasOnCable = cable; retryAt = DateTime.MinValue; }
        if (!cable && edit != null && !viewing && !Dirty) { viewing = true; Fill(); }
        if (DateTime.UtcNow < retryAt) return;
        if (cable) { if (edit == null || viewing) LoadFromKeyboard(); }
        else if (edit == null && online && WindowState != FormWindowState.Minimized) LoadFromRadio();
    }

    // Um valor fora da lista fica em branco e só muda se a pessoa escolher outro.
    static void Pick(ComboBox c, int i) { c.SelectedIndex = i >= 0 && i < c.Items.Count ? i : -1; }

    void Fill()
    {
        filling = true;
        byte[] b = edit.Light; int fx = b[LightBlock.Effect];
        LightBlock.Fx f = Array.Find(LightBlock.Effects, x => x.Id == fx);
        effect.SelectedItem = f;
        brightness.Enabled = f != null; speed.Enabled = f != null && f.Speed; palette.Enabled = f != null && f.Color;
        if (f != null)
        {
            brightness.Value = Math.Min(9, LightBlock.Brightness(b, fx)); speed.Value = Math.Min(4, LightBlock.Speed(b, fx));
            palette.Selected = LightBlock.Color(b, fx);
            var c = new Color[7];
            for (int i = 0; i < 7; i++) { int o = Math.Min((fx * 7 + i) * 3, F75.PaletteColors - 3); c[i] = Color.FromArgb(edit.Palette[o], edit.Palette[o + 1], edit.Palette[o + 2]); }
            palette.Colors = c;
        }
        editColor.Enabled = palette.Enabled && palette.Selected < 7;
        brightnessText.Text = brightness.Value == 0 ? "apagado" : brightness.Value + " de 9"; speedText.Text = speed.Enabled ? speed.Value + " de 4" : "";
        palette.Invalidate();
        Pick(side, b[LightBlock.Side]); Pick(knob, b[LightBlock.Knob]); Pick(system, b[LightBlock.System]); Pick(debounce, b[LightBlock.Debounce]);
        Pick(sleep, Array.IndexOf(SleepUnits, (int)b[LightBlock.Sleep])); winLock.Checked = b[LightBlock.WinLock] != 0;
        FillTurn();
        filling = false;
        paint.Invalidate(); FillKey(false);
        UpdateState();
    }

    bool Dirty { get { return edit != null && !edit.SameAs(saved); } }

    void UpdateState()
    {
        bool ready = edit != null;
        guide.Visible = battery.Visible = batteryHint.Visible = !ready; batteryText.Visible = ready;
        for (int i = 0; i < pages.Count; i++) { pages[i].Visible = ready && nav[i].Checked; pages[i].Enabled = !busy; nav[i].Enabled = ready; }
        apply.Enabled = Dirty && !busy && !viewing; undo.Enabled = !busy && (viewing || Dirty);
        undo.Text = viewing ? "Ler de novo" : "Descartar";
        if (busy) return;
        status.Text = !ready ? "Esperando o teclado…" : viewing ? "Só consulta. Para mudar, conecte o cabo e ponha a chave do teclado em USB." : Dirty ? "Há mudanças que ainda não foram para o teclado." : "Tudo igual ao que está no teclado.";
    }

    const string Reading = "Lendo o teclado… não digite agora.";

    void LoadFromKeyboard()
    {
        Work(Reading, () =>
        {
            using (var k = new F75())
            {
                Settings s = k.ReadAll(n => Step(Reading, 2 * n)), first = FirstBackup(s);
                return () => Show(s, first);
            }
        }, () => retryAt = DateTime.UtcNow.AddSeconds(2));
    }

    // Cada tentativa pelo rádio gasta bateria, por isso a espera maior depois de uma falha.
    void LoadFromRadio()
    {
        Work(Reading, () =>
        {
            using (var k = new RadioReader())
            {
                Settings s = k.ReadAll(n => Step(Reading, 2 * n)), first = s;
                string path = Path.Combine(folder, "original-cabo.f75");
                try { if (File.Exists(path)) first = Settings.Load(path); } catch (KeyboardException) { }   // só serve para marcar as teclas alteradas
                return () => Show(s, first);
            }
        }, () => retryAt = DateTime.UtcNow.AddSeconds(15));
    }

    Settings FirstBackup(Settings now)
    {
        string path = Path.Combine(folder, "original-cabo.f75");
        if (File.Exists(path)) return Settings.Load(path);
        Directory.CreateDirectory(folder); now.Save(path);
        return now.Clone();
    }

    void Apply()
    {
        const string text = "Gravando… não digite nem tire o cabo.";
        Settings from = saved, to = edit.Clone();
        writing = true;
        Work(text, () =>
        {
            using (var k = new F75())
            {
                Settings kept = k.Apply(from, to, n => Step(text, n));
                return () => { Show(kept, original); status.Text = "Gravado e conferido. Pode voltar a chave para 2.4G."; };
            }
        }, null);
    }

    void Step(string text, int n) { Post(() => status.Text = text + " " + n * 10 + "%"); }
    void Post(Action a) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }

    // Fala com o teclado fora da thread da janela; "job" devolve o que fazer na janela ao terminar.
    void Work(string text, Func<Action> job, Action failed)
    {
        busy = true; UpdateState(); status.Text = text;
        var t = new Thread(() =>
        {
            Action done; string error = null;
            try { done = job(); }
            catch (Exception e)
            {
                if (!(e is KeyboardException || e is IOException || e is UnauthorizedAccessException)) error = "Erro inesperado: " + e.Message; else error = e.Message;
                done = null;
            }
            Post(() =>
            {
                busy = writing = false; UpdateState();
                if (error == null) { done(); return; }
                // A leitura tenta de novo sozinha; um aviso por cima atrapalharia a cada tentativa.
                if (failed != null) { status.Text = error; failed(); }
                else MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            });
        });
        t.Start();   // não é de segundo plano: fechar o app não interrompe uma gravação
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (writing) { e.Cancel = true; status.Text = "Espere terminar a gravação."; }
        else if (Dirty && e.CloseReason == CloseReason.UserClosing)
            e.Cancel = MessageBox.Show(this, "Há mudanças que não foram para o teclado. Fechar e perdê-las?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes;
        base.OnFormClosing(e);
    }

    public void ShowBattery(Snapshot s)
    {
        online = s.Link == Link.Online;
        battery.Display(s);
        batteryText.Text = "Bateria: " + (s.Percent > 0 ? s.Percent + "%" : "sem leitura") + " (" + (s.Live ? Texts.Status(s) : s.Link == Link.UsbMode && s.Percent > 0 ? "lida " + Texts.When(s.Updated) + "; atualiza com a chave em 2.4G" : Texts.Detail(s)) + ")" + (online ? ". No teclado: segure Fn + B." : "");   // no modo USB o Fn + B não acende
    }

    public void ShowPage(int i) { nav[i].Checked = true; }
    public void PickKey(int i) { map.Selected = i; FillKey(true); }
}
