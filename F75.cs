// Leitura e gravação das configurações do AULA F75 pelo cabo USB (258A:010C).
//
// Protocolo baseado em aula-f75-hub, lumen75, NightCave, aula-f75-alternative e aula-keybind (MIT, ver LICENCAS.txt).
//
// Relatório de 520 bytes: [06, comando, camada, 0, 1, 0, tamanho (2 bytes), dados...]
// Comando de leitura = comando de gravação | 0x80. Nada é confirmado, então toda gravação é lida de volta.
//
// Regras de segurança, não remover:
//  - só pelo cabo: gravar pelo rádio já deixou um F75 sem digitar até regravarem o firmware;
//  - só o F75 original (código CD): outros modelos usam os mesmos números USB;
//  - só os comandos listados aqui: outros leem ou gravam o firmware (08, 88, 8B, 8E, 91);
//  - no bloco de luz, só mudam bytes de significado conhecido (LightBlock.Known); o resto vai como foi lido.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

sealed class KeyboardException : Exception { public KeyboardException(string m) : base(m) { } }

sealed class KeysUp
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    readonly Stopwatch sinceCheck = Stopwatch.StartNew();
    Stopwatch quiet;

    // Enquanto responde, o teclado pode perder o aviso de tecla solta e deixá-la repetindo.
    // Exige 350 ms de pausa; numa sequência de pedidos sem digitação no meio, a pausa anterior ainda vale.
    public void Wait()
    {
        Stopwatch total = Stopwatch.StartNew();
        if (quiet == null || sinceCheck.ElapsedMilliseconds > 250) quiet = Stopwatch.StartNew();
        while (true)
        {
            for (int k = 0x08; k < 0xFF; k++)
                if (k != 0xE5 && k != 0xE7 && GetAsyncKeyState(k) != 0) { quiet.Restart(); break; }   // apertada agora ou desde a última checagem
            sinceCheck.Restart();
            if (quiet.ElapsedMilliseconds >= 350) return;
            if (total.ElapsedMilliseconds > 8000) throw new KeyboardException("Pare de digitar por um instante e tente de novo.");
            Thread.Sleep(15);
        }
    }
}

sealed class F75 : IDisposable
{
    public const byte Keymap = 0x03, Light = 0x04, Colors = 0x06, Palette = 0x0A;
    public const int Keys = 126, PageSize = 512, ColorsSize = 378, LightSize = 128, PaletteColors = 23 * 21;
    const int ReportSize = 520, Header = 8;
    const string CablePath = "vid_258a&pid_010c";
    const string Busy = "O teclado não respondeu pelo cabo. Tente de novo.";

    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, [Out] ushort[] caps);

    readonly SafeFileHandle device;
    DateTime lastWrite = DateTime.MinValue;
    readonly KeysUp keys = new KeysUp();

    public static bool OnCable() { return Hid.Paths().Exists(p => p.Contains(CablePath)); }

    public F75()
    {
        foreach (string path in Hid.Paths())
        {
            if (!path.Contains(CablePath)) continue;
            SafeFileHandle h = Hid.Open(path);
            if (!h.IsInvalid && IsConfigChannel(h)) { device = h; break; }
            h.Dispose();
        }
        if (device == null) throw new KeyboardException("Teclado não encontrado no cabo.");
        try { CheckModel(); } catch { Dispose(); throw; }
    }

    public void Dispose() { device.Dispose(); }

    static bool IsConfigChannel(SafeFileHandle h)
    {
        IntPtr p;
        if (!HidD_GetPreparsedData(h, out p)) return false;
        var caps = new ushort[32];   // [1] = usage page, [4] = tamanho do relatório de recurso
        HidP_GetCaps(p, caps); HidD_FreePreparsedData(p);
        return caps[1] == 0xFF00 && caps[4] == ReportSize;
    }

    // Logo depois de gravar, o teclado fica ocupado salvando.
    void Settle()
    {
        double wait = 500 - (DateTime.UtcNow - lastWrite).TotalMilliseconds;
        if (wait > 0) Thread.Sleep((int)Math.Min(wait, 500));
    }

    public static byte[] Report(byte command, int sub, int length, byte[] data)
    {
        var b = new byte[ReportSize];
        b[0] = 6; b[1] = command; b[2] = (byte)sub; b[4] = 1; b[6] = (byte)length; b[7] = (byte)(length >> 8);
        if (data != null) Array.Copy(data, 0, b, Header, data.Length);
        return b;
    }

    byte[] Ask(byte[] request, int length)
    {
        if (!HidD_SetFeature(device, request, ReportSize)) throw new KeyboardException("O teclado foi desconectado do cabo.");
        Thread.Sleep(20);
        var r = new byte[ReportSize]; r[0] = 6;
        if (!HidD_GetFeature(device, r, ReportSize)) return null;
        if (r[0] != 6 || r[1] != request[1] || r[2] != request[2]) return null;
        var d = new byte[length]; Array.Copy(r, Header, d, 0, length);
        return d;
    }

    void CheckModel()
    {
        for (int i = 0; i < 4; i++)
        {
            keys.Wait();
            byte[] m = Ask(Report(0x82, 1, 6, null), 6);
            if (m != null && Array.Exists(m, x => x != 0))   // ocupado, pode responder só zeros
            {
                if (m[0] == 3 && m[1] == 0 && m[2] == 0 && m[3] == 0 && m[4] == 0 && m[5] == 0xCD) return;
                throw new KeyboardException("Este teclado não é o AULA F75 sem fio (código " + BitConverter.ToString(m) + "). Configuração bloqueada por segurança.");
            }
            Thread.Sleep(120);
        }
        throw new KeyboardException(Busy);
    }

    static int Size(byte command) { return command == Light ? LightSize : command == Colors ? ColorsSize : PageSize; }

    // Onde o teclado põe a marca 5A A5; ocupado, ele pode responder com o bloco incompleto.
    static bool Marked(byte command, byte[] d)
    {
        int at = command == Light ? 126 : command == Palette ? 506 : -1;
        return at < 0 || d[at] == 0x5A && d[at + 1] == 0xA5;
    }

    byte[] ReadOnce(byte command, int sub)
    {
        for (int i = 0; i < 4; i++)
        {
            keys.Wait();
            byte[] d = Ask(Report((byte)(command | 0x80), sub, Size(command), null), Size(command));
            if (d != null && Marked(command, d)) return d;
            Thread.Sleep(120);
        }
        throw new KeyboardException(Busy);
    }

    // Só o bloco de luz e a paleta têm marca de validade; por isso toda tabela é lida duas vezes e comparada.
    public byte[] Read(byte command, int sub)
    {
        if (command != Keymap && command != Light && command != Colors && command != Palette || sub < 0 || sub > (command == Keymap ? 1 : 0))
            throw new InvalidOperationException("leitura não permitida");
        Settle();
        byte[] a = ReadOnce(command, sub);
        for (int i = 0; i < 4; i++)
        {
            byte[] b = ReadOnce(command, sub);
            if (Same(a, b)) return a;
            a = b;
        }
        throw new KeyboardException("As leituras do teclado não batem entre si. Tente de novo.");
    }

    public void Write(byte command, int sub, byte[] data)
    {
        if (data.Length != Size(command) || !Marked(command, data)) throw new InvalidOperationException("dados inválidos");
        byte[] now = Read(command, sub);   // também recusa comandos fora da lista
        if (Same(now, data)) return;
        if (command == Light)
            for (int i = 0; i < data.Length; i++)
                if (data[i] != now[i] && !LightBlock.Known(i)) throw new InvalidOperationException("byte desconhecido: " + i);
        keys.Wait();
        if (!HidD_SetFeature(device, Report(command, sub, data.Length, data), ReportSize)) throw new KeyboardException("O teclado foi desconectado do cabo.");
        lastWrite = DateTime.UtcNow;
        if (!Same(Read(command, sub), data)) throw new KeyboardException("O teclado não guardou a mudança. Tente de novo.");
    }

    public Settings ReadAll(Action<int> progress)
    {
        var s = new Settings();
        s.Light = Read(Light, 0); progress(1);
        s.Palette = Read(Palette, 0); progress(2);
        s.Colors = Read(Colors, 0); progress(3);
        s.Layers[0] = Read(Keymap, 0); progress(4);
        s.Layers[1] = Read(Keymap, 1); progress(5);
        // Camada vazia seria uma leitura ruim: gravá-la de volta apagaria todas as teclas.
        if (!s.Plausible()) throw new KeyboardException("O teclado enviou dados que não parecem de um F75. Nada foi mudado.");
        return s;
    }

    // Leva para o teclado o que difere em "to", tabela por tabela. Devolve o que ficou gravado.
    public Settings Apply(Settings from, Settings to, Action<int> progress)
    {
        if (from.FromRadio || to.FromRadio) throw new InvalidOperationException("leitura do 2.4G não pode ser gravada");
        if (!to.Plausible()) throw new KeyboardException("Configuração inválida. Nada foi mudado.");
        Settings now = ReadAll(progress), next = now.Clone();
        // O teclado também muda brilho e efeito pelos próprios atalhos: só vale o que foi alterado aqui.
        Merge(next.Light, from.Light, to.Light, LightBlock.Known);
        Merge(next.Palette, from.Palette, to.Palette, i => i < PaletteColors);
        Merge(next.Colors, from.Colors, to.Colors, i => true);
        for (int l = 0; l < 2; l++) Merge(next.Layers[l], from.Layers[l], to.Layers[l], i => i < 4 * Keys);
        bool palette = !Same(now.Palette, next.Palette);
        for (int l = 0; l < 2; l++) { if (!Same(now.Layers[l], next.Layers[l])) Write(Keymap, l, next.Layers[l]); progress(6 + l); }
        if (palette) Write(Palette, 0, next.Palette);
        if (!Same(now.Colors, next.Colors)) Write(Colors, 0, next.Colors);
        progress(8);
        if (palette && Same(now.Light, next.Light))
        {
            // Regravar o mesmo bloco de luz é o que faz a paleta nova aparecer.
            Settle(); keys.Wait();
            HidD_SetFeature(device, Report(Light, 0, LightSize, next.Light), ReportSize);
            lastWrite = DateTime.UtcNow;
            if (!Same(Read(Light, 0), next.Light)) throw new KeyboardException("O teclado não guardou a mudança. Tente de novo.");
        }
        else if (!Same(now.Light, next.Light)) Write(Light, 0, next.Light);
        progress(10);
        return next;
    }

    static void Merge(byte[] target, byte[] from, byte[] to, Func<int, bool> allowed)
    { for (int i = 0; i < target.Length; i++) if (to[i] != from[i] && allowed(i)) target[i] = to[i]; }

    public static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }
}

// Todas as tabelas do teclado. Os bytes desconhecidos ficam como foram lidos.
sealed class Settings
{
    public byte[] Light, Palette, Colors;
    public byte[][] Layers = new byte[2][];   // normal e com Fn
    // Lido pelo 2.4G: só para mostrar. O bloco de luz do rádio difere do bloco do cabo.
    public bool FromRadio;

    public Settings Clone()
    {
        var s = new Settings { FromRadio = FromRadio, Light = (byte[])Light.Clone(), Palette = (byte[])Palette.Clone(), Colors = (byte[])Colors.Clone() };
        for (int i = 0; i < 2; i++) s.Layers[i] = (byte[])Layers[i].Clone();
        return s;
    }

    public bool SameAs(Settings o)
    {
        return F75.Same(Light, o.Light) && F75.Same(Palette, o.Palette) && F75.Same(Colors, o.Colors) && F75.Same(Layers[0], o.Layers[0]) && F75.Same(Layers[1], o.Layers[1]);
    }

    // Um F75 utilizável sempre tem uma tecla Fn e quase todas as teclas com função.
    public bool Plausible()
    {
        int used = 0; bool fn = false;
        for (int i = 0; i < F75.Keys; i++)
        {
            byte[] e = KeyMap.Entry(Layers[0], i);
            if (!F75.Same(e, new byte[4])) used++;
            if (e[0] == 0x0D) fn = true;
        }
        return fn && used >= 40 && Light[126] == 0x5A && Light[127] == 0xA5 && Light[0] == 0;
    }

    // Arquivo de backup: uma linha "nome=hex" por tabela.
    const string Header = "BateriaTeclado backup AULA F75 cabo v2";

    public void Save(string path)
    {
        if (FromRadio) throw new InvalidOperationException("leitura do 2.4G não serve de backup");
        var t = new StringBuilder(Header + "\r\n");
        t.AppendLine("luz=" + Hex(Light)); t.AppendLine("paleta=" + Hex(Palette)); t.AppendLine("cores=" + Hex(Colors));
        for (int i = 0; i < 2; i++) t.AppendLine("camada" + i + "=" + Hex(Layers[i]));
        File.WriteAllText(path, t.ToString());
    }

    public static Settings Load(string path)
    {
        string[] lines = File.ReadAllLines(path);
        if (lines.Length == 0 || lines[0] != Header) throw new KeyboardException("Este arquivo não é um backup deste app.");
        var map = new Dictionary<string, byte[]>();
        try
        {
            foreach (string l in lines) { int i = l.IndexOf('='); if (i > 0) map[l.Substring(0, i)] = Bytes(l.Substring(i + 1)); }
        }
        catch (FormatException) { throw new KeyboardException("O arquivo de backup está danificado."); }
        var s = new Settings();
        s.Light = Get(map, "luz", F75.LightSize); s.Palette = Get(map, "paleta", F75.PageSize); s.Colors = Get(map, "cores", F75.ColorsSize);
        for (int i = 0; i < 2; i++) s.Layers[i] = Get(map, "camada" + i, F75.PageSize);
        if (!s.Plausible()) throw new KeyboardException("O arquivo de backup está danificado.");
        return s;
    }

    static byte[] Get(Dictionary<string, byte[]> m, string name, int size)
    {
        byte[] b;
        if (!m.TryGetValue(name, out b) || b.Length != size) throw new KeyboardException("O arquivo de backup está incompleto.");
        return b;
    }

    public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", ""); }

    public static byte[] Bytes(string s)
    {
        var b = new byte[s.Length / 2];
        for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
        return b;
    }
}
