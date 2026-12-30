// Leitura das configurações do AULA F75 pelo receptor 2.4G (3554:FA09), só para mostrar na tela.
//
// Quadro de 20 bytes: [13, comando, total, índice, (sub << 4) | tamanho, 14 bytes de dados, soma]
//
// Regra de segurança, não remover: esta classe nunca grava. Gravar pelo rádio já deixou um F75 sem
// digitar até regravarem o firmware. Request só monta pedidos de leitura, sem dados.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32.SafeHandles;

sealed class RadioReader : IDisposable
{
    const byte Model = 0x05, Keymap = 0x41, Colors = 0x42, Light = 0x44, Palette = 0x49;
    const string Asleep = "O teclado não respondeu. Aperte uma tecla para acordá-lo.";

    public static volatile bool InUse;   // o monitor de bateria espera, para os pedidos não se misturarem

    readonly SafeFileHandle reader, writer;   // separados: um ReadFile pendente bloquearia o WriteFile
    readonly BlockingCollection<byte[]> inbox = new BlockingCollection<byte[]>();
    readonly KeysUp keys = new KeysUp();
    readonly Thread thread;

    public RadioReader()
    {
        InUse = true;
        try
        {
            string path = Hid.Paths().Find(p => p.Contains("vid_3554&pid_fa09&mi_01&col01"));
            if (path == null) throw new KeyboardException("Receptor 2.4G não encontrado.");
            reader = Hid.Open(path); writer = Hid.Open(path);
            if (reader.IsInvalid || writer.IsInvalid) throw new KeyboardException("Não foi possível abrir o receptor 2.4G.");
            thread = new Thread(ReadLoop); thread.IsBackground = true; thread.Start();
            CheckModel();
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        if (thread != null) { Hid.CancelIoEx(reader, IntPtr.Zero); thread.Join(1000); }
        if (reader != null) reader.Dispose();
        if (writer != null) writer.Dispose();
        InUse = false;
    }

    void ReadLoop()
    {
        var b = new byte[20]; int got;
        try { while (Hid.ReadFile(reader, b, 20, out got, IntPtr.Zero)) if (got == 20) inbox.Add((byte[])b.Clone()); }
        catch (ObjectDisposedException) { }
    }

    static byte Sum(byte[] p) { int s = 0; for (int i = 0; i < 19; i++) s += p[i]; return (byte)s; }

    public static byte[] Request(byte command, int sub)
    {
        if (command != Model && command != Keymap && command != Colors && command != Light && command != Palette || sub < 0 || sub > (command == Keymap ? 1 : 0))
            throw new InvalidOperationException("pedido não permitido pelo 2.4G");
        var p = new byte[20];
        p[0] = 0x13; p[1] = command; p[2] = 1; p[4] = (byte)(sub << 4);
        p[19] = Sum(p);
        return p;
    }

    void Ask(byte command, int sub)
    {
        keys.Wait();
        byte[] old; while (inbox.TryTake(out old, 5)) { }
        byte[] p = Request(command, sub); int sent;
        if (!Hid.WriteFile(writer, p, p.Length, out sent, IntPtr.Zero)) throw new KeyboardException("O receptor 2.4G foi desconectado.");
    }

    byte[] Receive(int ms)
    {
        byte[] p;
        return inbox.TryTake(out p, ms) && p[0] == 0x13 && Sum(p) == p[19] ? p : null;
    }

    void CheckModel()
    {
        for (int i = 0; i < 3; i++)
        {
            Ask(Model, 0);
            var t = Stopwatch.StartNew();
            while (t.ElapsedMilliseconds < 700)
            {
                byte[] r = Receive(200);
                if (r == null || r[1] != Model) continue;
                if (r[5] == 3 && r[10] == 0xCD) return;
                throw new KeyboardException("Este teclado não é o AULA F75 sem fio (código " + r[10].ToString("X2") + ").");
            }
        }
        throw new KeyboardException(Asleep);
    }

    // "padded" é o tamanho da mesma tabela no cabo, que tem alguns bytes a mais no fim.
    byte[] Read(byte command, int sub, int size, int padded)
    {
        var parts = new SortedDictionary<int, byte[]>();
        for (int round = 0; round < 5; round++)
        {
            Ask(command, sub);
            var t = Stopwatch.StartNew(); long last = -1;
            while (t.ElapsedMilliseconds < 1500 && (last < 0 || t.ElapsedMilliseconds - last < 300))
            {
                byte[] r = Receive(100);
                if (r == null || r[1] != command) continue;
                if ((r[2] & 0x80) != 0) throw new KeyboardException("O teclado recusou a leitura.");
                last = t.ElapsedMilliseconds;
                var d = new byte[Math.Min(14, r[4] & 0x0F)];
                Array.Copy(r, 5, d, 0, d.Length);
                parts[r[3]] = d;   // um pedaço perdido chega na próxima tentativa
                if (parts.Count < r[2]) continue;
                var all = new List<byte>();
                foreach (byte[] p in parts.Values) all.AddRange(p);
                if (all.Count < size) throw new KeyboardException("O teclado enviou dados incompletos.");
                var result = new byte[padded];
                all.CopyTo(0, result, 0, size);
                return result;
            }
        }
        throw new KeyboardException(parts.Count == 0 ? Asleep : "Sinal fraco. Aproxime o teclado do receptor.");
    }

    public Settings ReadAll(Action<int> progress)
    {
        var s = new Settings { FromRadio = true };
        s.Light = Read(Light, 0, F75.LightSize, F75.LightSize); progress(1);
        s.Palette = Read(Palette, 0, 490, F75.PageSize); progress(2);
        s.Colors = Read(Colors, 0, F75.ColorsSize, F75.ColorsSize); progress(3);
        for (int l = 0; l < 2; l++) { s.Layers[l] = Read(Keymap, l, 4 * F75.Keys, F75.PageSize); progress(4 + l); }
        if (!s.Plausible()) throw new KeyboardException("O teclado enviou dados que não parecem de um F75.");
        return s;
    }
}
