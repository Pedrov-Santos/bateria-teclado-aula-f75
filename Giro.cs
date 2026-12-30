// Troca o que o giro do botão faz, enquanto o app está aberto. Nada é gravado no teclado.
//
// O botão, em modo volume, manda as teclas de volume do Windows. Um gancho de teclado as segura, e o
// canal de mídia deste teclado, lido em paralelo, diz se vieram dele: as dele viram a função escolhida,
// as dos outros aparelhos são devolvidas ao Windows.
// Não usar Raw Input na página 0C: com ela registrada, as teclas de volume não chegaram ao gancho.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

enum KnobAction { Keyboard, Scroll, ScrollSideways, Zoom, Track, Keys }

// A escolha fica num arquivo ao lado do .exe: "função;tecla à esquerda;tecla à direita".
sealed class KnobChoice
{
    public KnobAction Action = KnobAction.Keyboard;
    public Keys Left = Keys.Left, Right = Keys.Right;

    public static KnobChoice Load(string path)
    {
        var c = new KnobChoice();
        try
        {
            string[] f = File.ReadAllText(path).Trim().Split(';');
            int a, l, r;
            if (f.Length == 3 && int.TryParse(f[0], out a) && int.TryParse(f[1], out l) && int.TryParse(f[2], out r) && Enum.IsDefined(typeof(KnobAction), a))
            { c.Action = (KnobAction)a; c.Left = (Keys)l; c.Right = (Keys)r; }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return c;
    }

    public void Save(string path) { File.WriteAllText(path, (int)Action + ";" + (int)Left + ";" + (int)Right); }

    public static string Name(Keys k)
    {
        string s = "";
        if ((k & Keys.Control) != 0) s += "Ctrl + ";
        if ((k & Keys.Shift) != 0) s += "Shift + ";
        if ((k & Keys.Alt) != 0) s += "Alt + ";
        k &= Keys.KeyCode;
        switch (k)
        {
            case Keys.Left: return s + "←"; case Keys.Right: return s + "→"; case Keys.Up: return s + "↑"; case Keys.Down: return s + "↓";
            case Keys.PageUp: return s + "PgUp"; case Keys.PageDown: return s + "PgDn"; case Keys.Return: return s + "Enter"; case Keys.Space: return s + "Espaço";
            case Keys.Back: return s + "Backspace"; case Keys.Escape: return s + "Esc";
        }
        if (k >= Keys.D0 && k <= Keys.D9) return s + (char)k;
        uint c = MapVirtualKey((uint)k, 2) & 0x7FFF;   // caractere da tecla no layout atual
        return s + (c > 32 ? ((char)c).ToString().ToUpperInvariant() : k.ToString());
    }
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
}

// Decide de quem é cada tecla de volume. O gancho e o canal de mídia chegam em ordem incerta.
sealed class VolumeSorter
{
    public const int Before = 150, After = 80;   // ms entre os dois avisos do mesmo giro
    readonly Action<bool> ours, others;          // true = aumentar volume (giro para a direita)
    readonly Queue<KeyValuePair<bool, long>> waiting = new Queue<KeyValuePair<bool, long>>();
    long lastOurs = long.MinValue / 2;

    public VolumeSorter(Action<bool> ours, Action<bool> others) { this.ours = ours; this.others = others; }

    public void Pressed(bool up, long now)
    {
        if (now - lastOurs <= Before) ours(up); else waiting.Enqueue(new KeyValuePair<bool, long>(up, now));
    }

    public void FromKeyboard(long now)
    {
        Expire(now); lastOurs = now;
        while (waiting.Count > 0) ours(waiting.Dequeue().Key);
    }

    // Ninguém do nosso teclado confirmou: era outro aparelho.
    public void Expire(long now) { while (waiting.Count > 0 && now - waiting.Peek().Value > After) others(waiting.Dequeue().Key); }
}

// Avisa a cada relatório de mídia deste teclado (volume, faixa...), pelo receptor ou pelo cabo.
sealed class MediaChannel : IDisposable
{
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, [Out] ushort[] caps);

    readonly Action report; readonly Dictionary<string, SafeFileHandle> open = new Dictionary<string, SafeFileHandle>();
    readonly System.Threading.Timer search; bool closed;

    public MediaChannel(Action report)
    {
        this.report = report;
        search = new System.Threading.Timer(delegate { Search(); }, null, 0, 2000);   // o teclado troca de canal quando a chave muda
    }

    void Search()
    {
        foreach (string path in Hid.Paths())
        {
            if (!path.Contains("vid_3554&pid_fa09") && !path.Contains("vid_258a&pid_010c")) continue;
            lock (open)
            {
                if (closed) return;
                if (open.ContainsKey(path)) continue;
                SafeFileHandle h = Hid.Open(path); int size = h.IsInvalid ? 0 : ReportSize(h);
                if (size == 0) { h.Dispose(); continue; }
                open[path] = h;
                var t = new Thread(() => ReadLoop(path, h, size)); t.IsBackground = true; t.Start();
            }
        }
    }

    // Tamanho do relatório de entrada, ou 0 se não for o canal de mídia (página 0C, uso 1).
    static int ReportSize(SafeFileHandle h)
    {
        IntPtr p;
        if (!HidD_GetPreparsedData(h, out p)) return 0;
        var caps = new ushort[32]; HidP_GetCaps(p, caps); HidD_FreePreparsedData(p);
        return caps[0] == 1 && caps[1] == 0x0C ? caps[2] : 0;
    }

    void ReadLoop(string path, SafeFileHandle h, int size)
    {
        var b = new byte[size]; int got;
        try { while (Hid.ReadFile(h, b, size, out got, IntPtr.Zero)) if (got > 0) report(); }
        catch (ObjectDisposedException) { }
        lock (open) open.Remove(path);
        h.Dispose();
    }

    public void Dispose()
    {
        search.Dispose();
        lock (open) { closed = true; foreach (SafeFileHandle h in open.Values) if (!h.IsClosed) Hid.CancelIoEx(h, IntPtr.Zero); }
    }

    public int Count { get { lock (open) return open.Count; } }
}

// Vive em sua própria thread: um gancho lento atrasaria a digitação no Windows inteiro.
sealed class KnobRemap : NativeWindow, IDisposable
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KeyInfo { public uint Vk, Scan, Flags, Time; public UIntPtr Extra; }
    // INPUT em x64: o tipo ocupa 8 bytes por causa do alinhamento; a união começa no 8 e tem 32.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public int Type;                 // 0 = mouse, 1 = teclado
        [FieldOffset(8)] public ushort Vk; [FieldOffset(12)] public uint KeyFlags; [FieldOffset(24)] public UIntPtr KeyExtra;
        [FieldOffset(16)] public int Wheel; [FieldOffset(20)] public uint MouseFlags;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint SendInput(int count, Input[] input, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    const int VolumeDown = 0xAE, VolumeUp = 0xAF, NextTrack = 0xB0, PreviousTrack = 0xB1, MediaReport = 0x8001;
    static readonly UIntPtr Mine = new UIntPtr(0x46373547);   // marca as teclas enviadas por este app

    readonly KnobChoice choice; readonly Action<string> log;
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    readonly Thread thread; readonly ManualResetEvent ready = new ManualResetEvent(false);
    readonly VolumeSorter sorter; readonly HookProc proc;
    ApplicationContext context; IntPtr hook; long lastTrack = -10000;

    public bool Working { get { return hook != IntPtr.Zero; } }

    public KnobRemap(KnobChoice c, Action<string> logger)
    {
        choice = c; log = logger ?? (s => { });
        sorter = new VolumeSorter(Turn, up => { log("volume de outro aparelho"); Send(Press(up ? VolumeUp : VolumeDown)); });
        proc = Hook;
        thread = new Thread(Run); thread.IsBackground = true; thread.SetApartmentState(ApartmentState.STA); thread.Start();
        ready.WaitOne(3000);
    }

    void Run()
    {
        context = new ApplicationContext();
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });   // janela só de mensagens
        IntPtr window = Handle;
        var media = new MediaChannel(() => PostMessage(window, MediaReport, IntPtr.Zero, IntPtr.Zero));
        hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
        using (var timer = new System.Windows.Forms.Timer { Interval = 30 })
        {
            timer.Tick += delegate { sorter.Expire(clock.ElapsedMilliseconds); };
            timer.Start(); ready.Set();
            Application.Run(context);
        }
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        media.Dispose();
        DestroyHandle();
    }

    public void Dispose() { context.ExitThread(); thread.Join(2000); }

    IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = (KeyInfo)Marshal.PtrToStructure(l, typeof(KeyInfo));
            if ((k.Vk == VolumeUp || k.Vk == VolumeDown) && k.Extra != Mine)
            {
                if ((int)w == 0x100 || (int)w == 0x104) { log("tecla de volume " + (k.Vk == VolumeUp ? "+" : "-") + " marcas=" + k.Flags); sorter.Pressed(k.Vk == VolumeUp, clock.ElapsedMilliseconds); }
                return new IntPtr(1);   // segura a tecla; quem não é nosso volta por SendInput
            }
        }
        return CallNextHookEx(hook, code, w, l);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == MediaReport) { log("aviso de mídia deste teclado"); sorter.FromKeyboard(clock.ElapsedMilliseconds); }
        base.WndProc(ref m);
    }

    void Turn(bool right)
    {
        log("giro para a " + (right ? "direita" : "esquerda") + ": " + choice.Action);
        // Uma faixa por vez: cada estalo do botão pularia uma música.
        if (choice.Action == KnobAction.Track)
        {
            if (clock.ElapsedMilliseconds - lastTrack < 400) return;
            lastTrack = clock.ElapsedMilliseconds;
        }
        Send(Build(choice, right));
    }

    public static int[][] Describe(KnobChoice c, bool right)   // para os testes: {tipo, tecla ou roda, marcas}
    { return Array.ConvertAll(Build(c, right), i => i.Type == 1 ? new[] { 1, (int)i.Vk, (int)i.KeyFlags } : new[] { 0, i.Wheel, (int)i.MouseFlags }); }

    static Input[] Build(KnobChoice c, bool right)
    {
        switch (c.Action)
        {
            case KnobAction.Scroll: return new[] { Wheel(right ? -120 : 120, 0x0800) };
            case KnobAction.ScrollSideways: return new[] { Wheel(right ? 120 : -120, 0x1000) };
            case KnobAction.Zoom: return new[] { Key(0x11, false), Wheel(right ? 120 : -120, 0x0800), Key(0x11, true) };
            case KnobAction.Track: return Press(right ? NextTrack : PreviousTrack);
            case KnobAction.Keys: return Press((int)(right ? c.Right : c.Left));
        }
        return Press(right ? VolumeUp : VolumeDown);
    }

    static Input[] Press(int keys)
    {
        var list = new List<Input>(); var held = new List<int>();
        if ((keys & (int)Keys.Control) != 0) held.Add(0x11);
        if ((keys & (int)Keys.Shift) != 0) held.Add(0x10);
        if ((keys & (int)Keys.Alt) != 0) held.Add(0x12);
        foreach (int m in held) list.Add(Key(m, false));
        list.Add(Key(keys & 0xFFFF, false)); list.Add(Key(keys & 0xFFFF, true));
        held.Reverse(); foreach (int m in held) list.Add(Key(m, true));
        return list.ToArray();
    }

    static Input Key(int vk, bool release)
    {
        bool extended = vk >= 0x21 && vk <= 0x2E || vk >= 0xA6 && vk <= 0xB7;
        return new Input { Type = 1, Vk = (ushort)vk, KeyFlags = (release ? 2u : 0) | (extended ? 1u : 0), KeyExtra = Mine };
    }
    static Input Wheel(int amount, uint flag) { return new Input { Type = 0, Wheel = amount, MouseFlags = flag }; }

    static void Send(Input[] list)
    {
        // Um Ctrl, Shift ou Alt que a pessoa já segura não pode ser solto pelo app.
        var kept = new List<Input>();
        foreach (Input i in list) if (i.Type != 1 || i.Vk < 0x10 || i.Vk > 0x12 || (GetAsyncKeyState(i.Vk) & 0x8000) == 0) kept.Add(i);
        SendInput(kept.Count, kept.ToArray(), Marshal.SizeOf(typeof(Input)));
    }
}

// Campo que guarda a combinação apertada nele.
sealed class KeyBox : TextBox
{
    public Keys Value; public event Action Picked;
    public KeyBox() { ReadOnly = true; TextAlign = HorizontalAlignment.Center; BorderStyle = BorderStyle.FixedSingle; Cursor = Cursors.Hand; }
    public void Set(Keys k) { Value = k; Text = KnobChoice.Name(k); }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        Keys code = k & Keys.KeyCode;
        if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin) return true;
        if (k == Keys.Tab || k == (Keys.Shift | Keys.Tab)) return base.ProcessCmdKey(ref m, k);   // Tab continua trocando de campo
        Set(k); if (Picked != null) Picked();
        return true;
    }
}
