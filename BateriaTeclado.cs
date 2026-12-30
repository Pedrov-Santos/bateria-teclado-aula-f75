// Monitor de bateria para teclados com receptor 2.4G Compx (USB 3554:FA09).
// Este arquivo só lê a bateria; as configurações ficam em F75.cs, Consulta24G.cs e Configurar.cs.
//
// Quadros de 20 bytes, ID 0x13: [13, comando, 1, 0, tamanho, dados..., soma dos 19 anteriores]
//   07 -> dados[0] = 1 se o teclado está conectado (quem responde é o receptor)
//   4A -> dados[0] = %, dados[1] bit 0x10 = cabo conectado (quem responde é o teclado)
//   0A -> aviso espontâneo: dados[0] = 05 (bateria: %, flags) ou 02 (conexão: 0/1)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("Bateria do Teclado")]

enum Link { NoReceiver, Asleep, Online, UsbMode }

sealed class Snapshot
{
    public Link Link = Link.NoReceiver;
    public int Percent = -1;            // -1 = ainda sem leitura
    public bool Cable;
    public DateTime Updated;
    public bool Live { get { return Link == Link.Online && Percent > 0; } }
    public Snapshot Clone() { return (Snapshot)MemberwiseClone(); }
}

static class Protocol
{
    public const int FrameSize = 20;

    public static byte[] Request(byte command)
    {
        var p = new byte[FrameSize];
        p[0] = 0x13; p[1] = command; p[2] = 0x01;
        p[19] = Sum(p);
        return p;
    }

    static byte Sum(byte[] p)
    {
        int s = 0;
        for (int i = 0; i < 19; i++) s += p[i];
        return (byte)s;
    }

    // Aplica um quadro ao estado. Devolve true se ele trouxe uma leitura de bateria.
    public static bool Apply(byte[] r, Snapshot s, DateTime now)
    {
        if (r.Length < FrameSize || r[0] != 0x13) return false;
        int command = r[1] & 0x7F;
        // Alguns teclados com este receptor deixam a soma em 0 na resposta de bateria.
        if (r[19] != Sum(r) && !(r[19] == 0 && command == 0x4A)) return false;

        if (command == 0x07) SetOnline(s, r[5] == 1);
        else if (command == 0x4A && (r[4] & 0x0F) >= 2) return Battery(s, r[5], r[6], now);
        else if (command == 0x0A && r[5] == 0x02) SetOnline(s, r[6] == 1);
        else if (command == 0x0A && r[5] == 0x05) return Battery(s, r[6], r[7], now);
        return false;
    }

    static void SetOnline(Snapshot s, bool online) { s.Link = online ? Link.Online : Link.Asleep; }

    static bool Battery(Snapshot s, int percent, int flags, DateTime now)
    {
        if (percent < 1 || percent > 100) return false;   // 0 não é leitura real
        s.Link = Link.Online;
        s.Percent = percent;
        s.Cable = (flags & 0x10) != 0;
        s.Updated = now;
        return true;
    }
}

static class Hid
{
    [StructLayout(LayoutKind.Sequential)]
    struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int index, ref InterfaceData d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData d, IntPtr detail, int size, IntPtr need, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, int share, IntPtr sec, int mode, int flags, IntPtr template);
    [DllImport("kernel32.dll")] public static extern bool ReadFile(SafeFileHandle h, byte[] b, int n, out int got, IntPtr o);
    [DllImport("kernel32.dll")] public static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int sent, IntPtr o);
    [DllImport("kernel32.dll")] public static extern bool CancelIoEx(SafeFileHandle h, IntPtr o);

    public static List<string> Paths()
    {
        var list = new List<string>();
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, null, IntPtr.Zero, 0x12);   // PRESENT | DEVICEINTERFACE
        if (set == new IntPtr(-1)) return list;
        IntPtr buffer = Marshal.AllocHGlobal(2048);
        try
        {
            var d = new InterfaceData(); d.Size = Marshal.SizeOf(typeof(InterfaceData));
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d); i++)
            {
                Marshal.WriteInt32(buffer, 8);   // tamanho da estrutura em x64
                if (SetupDiGetDeviceInterfaceDetail(set, ref d, buffer, 2048, IntPtr.Zero, IntPtr.Zero))
                    list.Add(Marshal.PtrToStringUni(new IntPtr(buffer.ToInt64() + 4)).ToLowerInvariant());
            }
        }
        finally { Marshal.FreeHGlobal(buffer); SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    public static SafeFileHandle Open(string path) { return CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); }
}

sealed class Monitor2G
{
    // Cada pedido 4A reinicia o temporizador de sono do teclado e gasta bateria. Por isso, sem cabo,
    // só se consulta depois de digitação, ou por WatchFor segundos após abrir a janela ou atualizar.
    const int OnlineEvery = 3, FastEvery = 10, TypingEvery = 60, RetryEvery = 30, BackoffEvery = 300, WatchFor = 120;

    readonly object gate = new object();
    readonly Snapshot state;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    readonly string logPath;
    volatile bool refresh, readerDead;
    DateTime askedAt = DateTime.MinValue;   // pedido 4A sem resposta
    DateTime nextBattery;
    int tries, misses;
    DateTime lastKey = DateTime.MinValue, lastAsk = DateTime.MinValue, lastHeld = DateTime.MinValue, watchUntil = DateTime.MinValue;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    public event Action<Snapshot> Changed;

    public Monitor2G(Snapshot initial, string log) { state = initial; logPath = log; }

    public void Start()
    {
        var t = new Thread(Run); t.IsBackground = true; t.Start();
    }

    public void Refresh()
    {
        lock (gate) watchUntil = DateTime.UtcNow.AddSeconds(WatchFor);
        refresh = true; wake.Set();
    }

    // Chamado a cada tecla deste teclado; só registra o momento, nunca qual tecla foi.
    public void KeyActivity() { lock (gate) lastKey = DateTime.UtcNow; }

    static bool AnyKeyHeld()
    {
        for (int k = 0x08; k < 0xFF; k++)
            if (k != 0xE5 && k != 0xE7 && (GetAsyncKeyState(k) & 0x8000) != 0) return true;
        return false;
    }

    void Run()
    {
        while (true)
        {
            try { Session(); }
            catch (Exception e) { Log("ERRO " + e.Message); }
            SetLink(Link.NoReceiver);
            wake.WaitOne(3000);
        }
    }

    void Session()
    {
        string path = Hid.Paths().Find(p => p.Contains("vid_3554&pid_fa09&mi_01&col01"));
        if (path == null) return;
        // Handles separados: um ReadFile pendente bloquearia o WriteFile no mesmo handle.
        using (SafeFileHandle reader = Hid.Open(path), writer = Hid.Open(path))
        {
            if (reader.IsInvalid || writer.IsInvalid) return;
            readerDead = false;
            lock (gate) { nextBattery = DateTime.MinValue; askedAt = DateTime.MinValue; misses = 0; }
            var t = new Thread(() => ReadLoop(reader)); t.IsBackground = true; t.Start();
            try
            {
                DateTime nextOnline = DateTime.MinValue;
                while (!readerDead)
                {
                    DateTime now = DateTime.UtcNow;
                    if (refresh)
                    {
                        refresh = false; nextOnline = DateTime.MinValue;
                        lock (gate) { nextBattery = DateTime.MinValue; misses = 0; }
                    }
                    if (!RadioReader.InUse && now >= nextOnline)
                    {
                        if (!Send(writer, 0x07)) return;
                        nextOnline = now.AddSeconds(OnlineEvery);
                        CheckUsbMode();
                    }
                    if (BatteryDue(now) && !Send(writer, 0x4A)) return;
                    wake.WaitOne(300);
                }
            }
            finally { Hid.CancelIoEx(reader, IntPtr.Zero); t.Join(1000); }
        }
    }

    // O pedido 4A vai pelo rádio até o teclado, então só é feito com ele acordado.
    bool BatteryDue(DateTime now)
    {
        lock (gate)
        {
            if (RadioReader.InUse) { askedAt = DateTime.MinValue; return false; }
            bool typing = (now - lastKey).TotalSeconds < 5;
            if (state.Link != Link.Online && !typing) { askedAt = DateTime.MinValue; return false; }

            bool resend = false;
            if (askedAt != DateTime.MinValue)
            {
                if ((now - askedAt).TotalSeconds < 1.3) return false;
                if (tries >= 3)
                {
                    askedAt = DateTime.MinValue;
                    misses++;
                    nextBattery = now.AddSeconds(misses < 3 ? RetryEvery : BackoffEvery);
                    return false;
                }
                resend = true;
            }
            else
            {
                if (now < nextBattery) return false;
                bool forced = nextBattery == DateTime.MinValue;
                if (!forced && !state.Cable && now > watchUntil && lastKey <= lastAsk) return false;
            }

            // Soltar uma tecla durante a consulta pode se perder e deixá-la "presa": esperar uma pausa.
            if (AnyKeyHeld()) lastHeld = now;
            if ((now - lastHeld).TotalSeconds < 0.3 || (now - lastKey).TotalSeconds < 0.3) return false;

            tries = resend ? tries + 1 : 1;
            askedAt = lastAsk = now;
            return true;
        }
    }

    bool Send(SafeFileHandle h, byte command)
    {
        int sent;
        byte[] p = Protocol.Request(command);
        if (command != 0x07) Log("TX " + BitConverter.ToString(p));
        return Hid.WriteFile(h, p, p.Length, out sent, IntPtr.Zero);
    }

    void ReadLoop(SafeFileHandle h)
    {
        try
        {
            var b = new byte[Protocol.FrameSize];
            int got;
            while (Hid.ReadFile(h, b, b.Length, out got, IntPtr.Zero))
                if (got == b.Length) Handle(b);
        }
        catch (Exception e) { Log("ERRO " + e.Message); }
        finally { readerDead = true; wake.Set(); }
    }

    void Handle(byte[] frame)
    {
        Snapshot copy;
        lock (gate)
        {
            Snapshot old = state.Clone();
            bool battery = Protocol.Apply(frame, state, DateTime.Now);
            // Sem conexão por rádio, mas em modo USB: não oscilar entre os dois estados.
            if (old.Link == Link.UsbMode && state.Link == Link.Asleep) state.Link = Link.UsbMode;
            if (battery)
            {
                askedAt = DateTime.MinValue; misses = 0;
                DateTime now = DateTime.UtcNow;
                nextBattery = now.AddSeconds(state.Cable || now < watchUntil ? FastEvery : TypingEvery);
            }
            // Acordou, ou aviso de conexão (também chega quando o cabo é mexido): ler logo.
            else if (state.Link == Link.Online && (old.Link != Link.Online || frame[1] == 0x0A))
                nextBattery = DateTime.MinValue;
            if (frame[1] != 0x07 || old.Link != state.Link) Log("RX " + BitConverter.ToString(frame));
            if (!battery && old.Link == state.Link) return;
            copy = state.Clone();
        }
        Raise(copy);
    }

    // Com a chave na posição USB o receptor perde o teclado e surge outro dispositivo (258A:010C).
    void CheckUsbMode()
    {
        lock (gate) if (state.Link == Link.Online) return;
        bool usb = Hid.Paths().Exists(p => p.Contains("vid_258a&pid_010c"));
        lock (gate) if (state.Link == Link.Online) return;
        SetLink(usb ? Link.UsbMode : Link.Asleep);
    }

    void SetLink(Link link)
    {
        Snapshot copy;
        lock (gate)
        {
            if (state.Link == link) return;
            state.Link = link;
            copy = state.Clone();
        }
        Raise(copy);
    }

    void Raise(Snapshot s) { var h = Changed; if (h != null) h(s); }

    public void Log(string text)
    {
        if (logPath == null) return;
        try { lock (wake) File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff ") + text + "\r\n"); }
        catch (IOException) { }
    }
}

// Guarda a última leitura ao lado do .exe, para mostrá-la enquanto o teclado dorme.
static class LastReading
{
    static string FilePath { get { return Path.Combine(Application.StartupPath, "ultima-leitura.txt"); } }

    public static void Save(Snapshot s)
    {
        try { File.WriteAllText(FilePath, s.Percent + ";" + s.Updated.ToString("s", CultureInfo.InvariantCulture)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static Snapshot Load()
    {
        var s = new Snapshot();
        try
        {
            string[] f = File.ReadAllText(FilePath).Split(';');
            int p; DateTime t;
            if (f.Length == 2 && int.TryParse(f[0], out p) && p >= 1 && p <= 100 &&
                DateTime.TryParse(f[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
            { s.Percent = p; s.Updated = t; }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return s;
    }
}

static class Texts
{
    public static string Status(Snapshot s)
    {
        switch (s.Link)
        {
            case Link.NoReceiver: return "Receptor não encontrado";
            case Link.UsbMode: return "No cabo, em modo USB";
            case Link.Asleep: return "Dormindo ou desligado";
        }
        if (s.Percent < 0) return "Conectado, lendo bateria…";
        if (!s.Cable) return "Não está carregando";
        return s.Percent < 100 ? "Carregando" : "No cabo, 100%";
    }

    public static string Detail(Snapshot s)
    {
        if (s.Link == Link.Online && s.Percent < 0) return "Se demorar, aperte uma tecla.";
        if (s.Live) return "Lido " + When(s.Updated);
        string last = s.Percent > 0 ? "Última leitura: " + When(s.Updated) : null;
        switch (s.Link)
        {
            case Link.NoReceiver: return last ?? "Conecte o receptor USB 2.4G.";
            case Link.UsbMode: return "Nível só aparece com a chave em 2.4G.";
            default: return last ?? "Aperte uma tecla para acordar.";
        }
    }

    public static string When(DateTime t)
    {
        if (t.Date == DateTime.Today) return "hoje às " + t.ToString("HH:mm");
        return t.ToString("dd/MM 'às' HH:mm");
    }
}

static class Theme
{
    public static bool Light(string value)
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            return k != null && Convert.ToInt32(k.GetValue(value, 0)) == 1;
    }

    public static Color Level(Snapshot s, bool light)
    {
        if (!s.Live) return light ? Color.FromArgb(120, 125, 132) : Color.FromArgb(150, 155, 163);
        if (!s.Cable && s.Percent <= 10) return light ? Color.FromArgb(196, 43, 43) : Color.FromArgb(255, 105, 97);
        if (!s.Cable && s.Percent <= 20) return light ? Color.FromArgb(166, 98, 0) : Color.FromArgb(245, 176, 65);
        return light ? Color.FromArgb(22, 128, 72) : Color.FromArgb(72, 207, 130);
    }

    public static PointF[] Bolt(float x, float y, float h)
    {
        float w = h * 0.62f;
        return new[] {
            new PointF(x + w * .62f, y), new PointF(x, y + h * .58f), new PointF(x + w * .44f, y + h * .58f),
            new PointF(x + w * .34f, y + h), new PointF(x + w, y + h * .40f), new PointF(x + w * .55f, y + h * .40f) };
    }
}

sealed class BatteryView : Control
{
    Snapshot s = new Snapshot();
    public bool Light;

    public BatteryView()
    {
        DoubleBuffered = true; ResizeRedraw = true;
        AccessibleRole = AccessibleRole.StaticText;
    }

    public void Display(Snapshot value)
    {
        s = value;
        AccessibleName = (s.Percent > 0 ? s.Percent + "%. " : "") + Texts.Status(s) + ". " + Texts.Detail(s);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float k = g.DpiX / 96f, left = 24 * k, width = Width - 48 * k;
        Color ink = Light ? Color.FromArgb(28, 30, 34) : Color.FromArgb(240, 242, 245);
        Color soft = Light ? Color.FromArgb(92, 97, 105) : Color.FromArgb(165, 171, 180);
        Color track = Light ? Color.FromArgb(222, 225, 230) : Color.FromArgb(58, 62, 69);
        Color level = Theme.Level(s, Light);
        StringFormat f = StringFormat.GenericTypographic;

        using (var big = new Font("Segoe UI Semibold", 44)) using (var mid = new Font("Segoe UI Semibold", 13))
        using (var small = new Font("Segoe UI", 9.5f)) using (var inkB = new SolidBrush(ink))
        using (var softB = new SolidBrush(soft)) using (var levelB = new SolidBrush(level)) using (var trackB = new SolidBrush(track))
        {
            g.DrawString(s.Percent > 0 ? s.Percent + "%" : "—", big, s.Live ? inkB : softB, left, 10 * k, f);

            var bar = new RectangleF(left, 98 * k, width, 12 * k);
            Pill(g, trackB, bar);
            if (s.Percent > 0) { bar.Width = Math.Max(bar.Height, width * s.Percent / 100f); Pill(g, levelB, bar); }

            float x = left;
            if (s.Live && s.Cable) { g.FillPolygon(levelB, Theme.Bolt(x, 130 * k, 20 * k)); x += 20 * k; }
            g.DrawString(Texts.Status(s), mid, inkB, x, 126 * k, f);
            g.DrawString(Texts.Detail(s), small, softB, left, 156 * k, f);
        }
    }

    static void Pill(Graphics g, Brush b, RectangleF r)
    {
        using (var p = new GraphicsPath())
        {
            p.AddArc(r.X, r.Y, r.Height, r.Height, 90, 180);
            p.AddArc(r.Right - r.Height, r.Y, r.Height, r.Height, 270, 180);
            p.CloseFigure();
            g.FillPath(b, p);
        }
    }
}

sealed class MainForm : Form
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "BateriaTeclado";

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    readonly BatteryView view = new BatteryView();
    readonly Button button = new Button(), settings = new Button();
    SettingsForm settingsForm;
    readonly string turnPath = Path.Combine(Application.StartupPath, "giro.txt");
    KnobChoice turn = new KnobChoice(); KnobRemap remap;
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Monitor2G monitor;
    Snapshot current;
    bool exiting, warned;
    IntPtr iconHandle;

    public MainForm(Snapshot initial, Monitor2G m)
    {
        monitor = m; current = initial;
        float k; using (Graphics g = CreateGraphics()) k = g.DpiX / 96f;
        Text = "Bateria do Teclado";
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size((int)(320 * k), (int)(242 * k));
        view.SetBounds(0, 0, ClientSize.Width, (int)(184 * k));
        button.Text = "Atualizar"; settings.Text = "Configurar teclado";
        button.SetBounds((int)(24 * k), (int)(190 * k), (int)(98 * k), (int)(34 * k));
        settings.SetBounds((int)(130 * k), (int)(190 * k), (int)(166 * k), (int)(34 * k));
        settings.Click += delegate { OpenSettings(); };
        button.Click += delegate { if (monitor != null) monitor.Refresh(); };
        Controls.Add(view); Controls.Add(button); Controls.Add(settings);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, delegate { OpenSettings(); });
        menu.Items.Add("Ver só a bateria", null, delegate { ShowWindow(); });
        menu.Items.Add("Atualizar", null, delegate { if (monitor != null) monitor.Refresh(); });
        var auto = new ToolStripMenuItem("Iniciar com o Windows");
        auto.Click += delegate { SetAutoStart(!AutoStart()); };
        menu.Items.Add(auto);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, delegate { exiting = true; Close(); });
        menu.Opening += delegate { auto.Checked = AutoStart(); };
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };

        SystemEvents.UserPreferenceChanged += OnPreference;
        ApplyTheme();
        Display(initial);
        if (monitor != null)
        {
            tray.Visible = true;
            turn = KnobChoice.Load(turnPath); StartTurn();
            IntPtr force = Handle;   // BeginInvoke exige o handle, mesmo com a janela oculta
            monitor.Changed += s => { try { BeginInvoke(new Action(() => Display(s))); } catch (InvalidOperationException) { } };
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RawDevice { public ushort Page, Usage; public int Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] struct RawHeader { public int Type, Size; public IntPtr Device, WParam; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(RawDevice[] d, int count, int size);
    [DllImport("user32.dll")] static extern int GetRawInputData(IntPtr h, int command, out RawHeader data, ref int size, int headerSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetRawInputDeviceInfo(IntPtr device, int command, System.Text.StringBuilder name, ref int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (monitor == null) return;
        var d = new RawDevice { Page = 1, Usage = 6, Flags = 0x100, Target = Handle };   // INPUTSINK
        RegisterRawInputDevices(new[] { d }, 1, Marshal.SizeOf(typeof(RawDevice)));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x00FF && monitor != null)   // WM_INPUT: lê só o cabeçalho (qual aparelho), não a tecla
        {
            RawHeader h; int size = Marshal.SizeOf(typeof(RawHeader));
            if (GetRawInputData(m.LParam, 0x10000005, out h, ref size, size) > 0)
            {
                var name = new System.Text.StringBuilder(512); int length = name.Capacity;
                if (GetRawInputDeviceInfo(h.Device, 0x20000007, name, ref length) > 0 &&
                    name.ToString().IndexOf("vid_3554&pid_fa09", StringComparison.OrdinalIgnoreCase) >= 0)
                    monitor.KeyActivity();
            }
        }
        base.WndProc(ref m);
    }

    public void ShowWindow()
    {
        Show(); WindowState = FormWindowState.Normal; Activate();
        if (monitor != null) monitor.Refresh();
    }

    void StartTurn()
    {
        if (remap != null) { remap.Dispose(); remap = null; }
        if (monitor != null && turn.Action != KnobAction.Keyboard) remap = new KnobRemap(turn, monitor.Log);
    }

    void ChangeTurn()
    {
        turn = settingsForm.Turn; StartTurn();
        string error = remap != null && !remap.Working ? "O Windows não deixou o app trocar a função do giro." : null;
        try { turn.Save(turnPath); }
        catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; error = "A escolha do giro vale agora, mas não pôde ser guardada: " + e.Message; }
        if (error != null) MessageBox.Show(settingsForm, error, settingsForm.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public void OpenSettings()
    {
        if (monitor != null) monitor.Refresh();
        if (settingsForm != null) { settingsForm.WindowState = FormWindowState.Normal; settingsForm.Activate(); return; }
        settingsForm = new SettingsForm(Path.Combine(Application.StartupPath, "backups"));
        settingsForm.Icon = (Icon)Icon.Clone();
        settingsForm.Turn = turn;
        settingsForm.TurnChanged += ChangeTurn;
        settingsForm.FormClosed += delegate { settingsForm = null; };
        settingsForm.ShowBattery(current);
        settingsForm.Show(); settingsForm.Activate();
    }

    public void Display(Snapshot s)
    {
        bool newReading = s.Live && s.Updated != current.Updated;
        current = s;
        view.Display(s);
        if (settingsForm != null) settingsForm.ShowBattery(s);
        string tip = "Teclado: " + (s.Percent > 0 ? s.Percent + "%, " : "") + Texts.Status(s);
        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        UpdateIcon();
        if (monitor == null) return;
        if (newReading) LastReading.Save(s);
        if (s.Live && (s.Cable || s.Percent > 25)) warned = false;
        if (s.Live && !s.Cable && s.Percent <= 20 && !warned)
        {
            warned = true;
            tray.ShowBalloonTip(5000, "Bateria do teclado baixa", "Restam " + s.Percent + "%. Conecte o cabo.", ToolTipIcon.Warning);
        }
    }

    void OnPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        try { BeginInvoke(new Action(() => { ApplyTheme(); UpdateIcon(); })); } catch (InvalidOperationException) { }
    }

    void ApplyTheme()
    {
        bool light = Theme.Light("AppsUseLightTheme");
        view.Light = light;
        BackColor = light ? Color.FromArgb(248, 249, 251) : Color.FromArgb(32, 34, 38);
        view.BackColor = BackColor;
        foreach (Button b in new[] { button, settings })
        {
            b.FlatStyle = FlatStyle.Flat; b.Font = new Font("Segoe UI", 9.5f);
            b.BackColor = light ? Color.White : Color.FromArgb(46, 49, 55);
            b.ForeColor = light ? Color.FromArgb(28, 30, 34) : Color.FromArgb(240, 242, 245);
            b.FlatAppearance.BorderColor = light ? Color.FromArgb(190, 195, 203) : Color.FromArgb(84, 89, 98);
        }
        int dark = light ? 0 : 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);   // barra de título escura
        view.Invalidate();
    }

    public static Bitmap DrawIcon(Snapshot s, bool light)
    {
        var bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        using (var b = new SolidBrush(Theme.Level(s, light)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            bool bolt = s.Live && s.Cable;
            string text = s.Percent > 0 ? s.Percent.ToString() : "?";
            float size = text.Length == 3 ? 17 : (bolt ? 20 : 25);
            using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var f = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                f.Alignment = StringAlignment.Center; f.LineAlignment = StringAlignment.Center;
                f.FormatFlags |= StringFormatFlags.NoWrap;
                g.DrawString(text, font, b, new RectangleF(-6, bolt ? 11 : 0, 44, bolt ? 22 : 32), f);
            }
            if (bolt) g.FillPolygon(b, Theme.Bolt(12, 0, 13));
        }
        return bmp;
    }

    void UpdateIcon()
    {
        IntPtr old = iconHandle;
        using (Bitmap b = DrawIcon(current, Theme.Light("SystemUsesLightTheme"))) iconHandle = b.GetHicon();
        tray.Icon = Icon = Icon.FromHandle(iconHandle);
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    static bool AutoStart()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k != null && k.GetValue(RunName) != null;
    }

    static void SetAutoStart(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --bandeja");
            else k.DeleteValue(RunName, false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Fechar a janela só a esconde; o app continua na bandeja.
        if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        tray.Visible = false;
        if (remap != null) remap.Dispose();
        SystemEvents.UserPreferenceChanged -= OnPreference;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { base.OnFormClosed(e); Application.ExitThread(); }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        bool first;
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BateriaTeclado", out first))
        {
            if (!first) { show.Set(); return; }   // já está aberto: só mostra a janela
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            string log = Array.IndexOf(args, "--log") >= 0 ? Path.Combine(Application.StartupPath, "quadros.log") : null;
            Snapshot last = LastReading.Load();
            var monitor = new Monitor2G(last.Clone(), log);
            var form = new MainForm(last, monitor);
            ThreadPool.RegisterWaitForSingleObject(show, delegate
            {
                try { form.BeginInvoke(new Action(form.OpenSettings)); } catch (InvalidOperationException) { }
            }, null, -1, false);
            monitor.Start();
            if (Array.IndexOf(args, "--bandeja") < 0) form.OpenSettings();
            Application.Run();
        }
    }
}
