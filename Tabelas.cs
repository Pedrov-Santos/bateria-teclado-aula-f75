// Significado dos bytes de configuração do AULA F75: efeitos, posições das teclas e ações.
using System;
using System.Collections.Generic;

static class LightBlock
{
    public const int Debounce = 3, Effect = 10, WinLock = 15, Side = 18, Sleep = 24, Knob = 26, System = 27, Slots = 58;
    public const int PerKey = 32, Multicolor = 7;

    // Bytes que podem ser gravados: os campos acima e o brilho/velocidade/cor dos 34 efeitos.
    public static bool Known(int i)
    {
        return i == Debounce || i == Effect || i == WinLock || i == Side || i == Sleep || i == Knob || i == System || i >= Slots && i < Slots + 68;
    }

    public sealed class Fx
    {
        public int Id; public string Name; public bool Speed, Color;
        public override string ToString() { return Name; }
    }

    static Fx F(int id, string name, bool speed, bool color) { return new Fx { Id = id, Name = name, Speed = speed, Color = color }; }

    // Só os números a que o firmware responde.
    public static readonly Fx[] Effects = {
        F(1, "Fixo", false, true), F(2, "Respiração", true, true), F(3, "Espectro", true, false), F(4, "Onda na fileira", true, true),
        F(5, "Gotas de chuva", true, true), F(6, "Onda", true, true), F(7, "Ondulação", true, true), F(8, "Cintilar", true, true),
        F(10, "Cobrinha", true, true), F(11, "Correnteza", true, true), F(12, "Reage ao toque", true, true),
        F(13, "Onda do centro", true, true), F(15, "Roda arco-íris", true, false), F(16, "Cascata", true, false),
        F(17, "Clarão do centro", true, true), F(PerKey, "Cores por tecla", false, false) };

    static int Slot(int effect) { return Slots + 2 * (effect - 1); }
    public static int Brightness(byte[] b, int fx) { return b[Slot(fx)]; }
    public static int Speed(byte[] b, int fx) { return b[Slot(fx) + 1] >> 4; }
    public static int Color(byte[] b, int fx) { return b[Slot(fx) + 1] & 15; }
    public static void SetBrightness(byte[] b, int fx, int v) { b[Slot(fx)] = (byte)v; }
    public static void SetSpeed(byte[] b, int fx, int v) { b[Slot(fx) + 1] = (byte)(v << 4 | Color(b, fx)); }
    public static void SetColor(byte[] b, int fx, int v) { b[Slot(fx) + 1] = (byte)(Speed(b, fx) << 4 | v); }
}

sealed class KeyPos
{
    public int Index; public string Label; public float X, Y, W;   // em unidades de tecla
    public KeyPos(int index, string label, int col, int row, int width)
    { Index = index; Label = label; X = col / 4f; W = width / 4f; Y = row == 0 ? 0 : row + .25f; }
}

static class KeyMap
{
    public const int KnobIndex = 84;

    public static readonly KeyPos[] Keys = Build();

    static KeyPos[] Build()
    {
        var k = new List<KeyPos>();
        k.Add(new KeyPos(0, "Esc", 0, 0, 4));
        int[] fcol = { 5, 9, 13, 17, 22, 26, 30, 34, 39, 43, 47, 51 };
        for (int i = 0; i < 12; i++) k.Add(new KeyPos(12 + 6 * i, "F" + (i + 1), fcol[i], 0, 4));
        k.Add(new KeyPos(KnobIndex, "Botão", 61, 0, 4));
        Row(k, 1, 0, "` 1 2 3 4 5 6 7 8 9 0 - =", 1);
        k.Add(new KeyPos(79, "Backspace", 52, 1, 8)); k.Add(new KeyPos(85, "Del", 61, 1, 4));
        k.Add(new KeyPos(2, "Tab", 0, 2, 6)); Row(k, 8, 6, "Q W E R T Y U I O P [ ]", 2);
        k.Add(new KeyPos(80, "\\", 54, 2, 6)); k.Add(new KeyPos(86, "PgUp", 61, 2, 4));
        k.Add(new KeyPos(3, "Caps", 0, 3, 7)); Row(k, 9, 7, "A S D F G H J K L ; '", 3);
        k.Add(new KeyPos(81, "Enter", 51, 3, 9)); k.Add(new KeyPos(87, "PgDn", 61, 3, 4));
        k.Add(new KeyPos(4, "Shift", 0, 4, 9)); Row(k, 10, 9, "Z X C V B N M , . /", 4);
        k.Add(new KeyPos(70, "Shift", 49, 4, 7)); k.Add(new KeyPos(82, "↑", 57, 4, 4)); k.Add(new KeyPos(88, "End", 61, 4, 4));
        k.Add(new KeyPos(5, "Ctrl", 0, 5, 5)); k.Add(new KeyPos(11, "Win", 5, 5, 5)); k.Add(new KeyPos(17, "Alt", 10, 5, 5));
        k.Add(new KeyPos(35, "Espaço", 15, 5, 25)); k.Add(new KeyPos(53, "Fn", 40, 5, 4)); k.Add(new KeyPos(59, "Ctrl", 44, 5, 4));
        k.Add(new KeyPos(77, "←", 53, 5, 4)); k.Add(new KeyPos(83, "↓", 57, 5, 4)); k.Add(new KeyPos(89, "→", 61, 5, 4));
        return k.ToArray();
    }

    // Numa fileira, o índice avança de 6 em 6 a cada tecla.
    static void Row(List<KeyPos> k, int first, int col, string labels, int row)
    {
        string[] l = labels.Split(' ');
        for (int i = 0; i < l.Length; i++) k.Add(new KeyPos(first + 6 * i, l[i], col + 4 * i, row, 4));
    }

    public static byte[] Entry(byte[] layer, int index) { var e = new byte[4]; Array.Copy(layer, 4 * index, e, 0, 4); return e; }
    public static void Set(byte[] layer, int index, byte[] entry) { Array.Copy(entry, 0, layer, 4 * index, 4); }
}

// Uma ação que pode ser atribuída a uma tecla (4 bytes no teclado).
sealed class KeyAction
{
    public string Name; public byte[] Code;
    public KeyAction(string name, params int[] c) { Name = name; Code = new[] { (byte)c[0], (byte)c[1], (byte)c[2], (byte)c[3] }; }
    public override string ToString() { return Name; }

    static KeyAction Media(string n, int usage) { return new KeyAction(n, 2, 0, usage >> 8, usage & 255); }

    public static readonly KeyAction[] MediaKeys = {
        Media("Tocar / pausar", 0xCD), Media("Parar", 0xB7), Media("Faixa anterior", 0xB6), Media("Próxima faixa", 0xB5),
        Media("Mudo", 0xE2), Media("Volume +", 0xE9), Media("Volume −", 0xEA), Media("Brilho da tela +", 0x6F), Media("Brilho da tela −", 0x70),
        Media("Página inicial do navegador", 0x223), Media("E-mail", 0x18A), Media("Calculadora", 0x192), Media("Meu computador", 0x194),
        Media("Favoritos", 0x22A), Media("Reprodutor de mídia", 0x183) };
    public static readonly KeyAction[] Mouse = {
        new KeyAction("Botão esquerdo", 1, 1, 1, 0), new KeyAction("Botão direito", 1, 2, 1, 0), new KeyAction("Botão do meio", 1, 3, 1, 0),
        new KeyAction("Botão voltar", 1, 4, 1, 0), new KeyAction("Botão avançar", 1, 5, 1, 0) };
    public static readonly KeyAction[] Functions = {
        new KeyAction("Desativada", 0, 0, 0, 0), new KeyAction("Brilho da luz +", 8, 3, 1, 0), new KeyAction("Brilho da luz −", 8, 3, 2, 0),
        new KeyAction("Velocidade do efeito +", 8, 4, 1, 0), new KeyAction("Velocidade do efeito −", 8, 4, 2, 0),
        new KeyAction("Bloquear tecla Win", 7, 0, 0, 1) };
    public static readonly KeyAction[] KeyCodes = BuildKeys();
    public static readonly string[] Modifiers = { "Ctrl", "Shift", "Alt", "Win", "Ctrl dir.", "Shift dir.", "Alt dir.", "Win dir." };

    static KeyAction[] BuildKeys()
    {
        var l = new List<KeyAction>();
        l.Add(new KeyAction("(só os modificadores)", 0, 0, 0, 0));
        for (int i = 0; i < 26; i++) l.Add(new KeyAction(((char)('A' + i)).ToString(), 0, 0, 0, 4 + i));
        for (int i = 0; i < 10; i++) l.Add(new KeyAction("1234567890".Substring(i, 1), 0, 0, 0, 0x1E + i));
        for (int i = 0; i < 12; i++) l.Add(new KeyAction("F" + (i + 1), 0, 0, 0, 0x3A + i));
        for (int i = 0; i < 12; i++) l.Add(new KeyAction("F" + (i + 13), 0, 0, 0, 0x68 + i));
        string[] a = { "Enter", "Esc", "Backspace", "Tab", "Espaço", "-", "=", "[", "]", "\\" };
        for (int i = 0; i < a.Length; i++) l.Add(new KeyAction(a[i], 0, 0, 0, 0x28 + i));
        string[] b = { ";", "'", "`", ",", ".", "/", "Caps Lock" };
        for (int i = 0; i < b.Length; i++) l.Add(new KeyAction(b[i], 0, 0, 0, 0x33 + i));
        string[] c = { "Print Screen", "Scroll Lock", "Pause", "Insert", "Home", "Page Up", "Delete", "End", "Page Down", "→", "←", "↓", "↑", "Num Lock",
            "Num /", "Num *", "Num -", "Num +", "Num Enter", "Num 1", "Num 2", "Num 3", "Num 4", "Num 5", "Num 6", "Num 7", "Num 8", "Num 9", "Num 0", "Num ." };
        for (int i = 0; i < c.Length; i++) l.Add(new KeyAction(c[i], 0, 0, 0, 0x46 + i));
        l.Add(new KeyAction("\\ (tecla ISO)", 0, 0, 0, 0x64)); l.Add(new KeyAction("Menu", 0, 0, 0, 0x65));
        l.Add(new KeyAction("/ (tecla ABNT2)", 0, 0, 0, 0x87));
        return l.ToArray();
    }

    public static string KeyName(int usage)
    {
        foreach (KeyAction k in KeyCodes) if (k.Code[3] == usage && usage != 0) return k.Name;
        return "tecla " + usage.ToString("X2");
    }

    public static string Describe(byte[] e)
    {
        foreach (KeyAction[] list in new[] { Functions, MediaKeys, Mouse })
            foreach (KeyAction k in list) if (F75.Same(k.Code, e)) return k.Name;
        if (e[0] == 0)
        {
            var parts = new List<string>();
            for (int i = 0; i < 8; i++) if ((e[1] & 1 << i) != 0) parts.Add(Modifiers[i]);
            if (e[2] != 0) parts.Add(KeyName(e[2]));
            if (e[3] != 0) parts.Add(KeyName(e[3]));
            return string.Join(" + ", parts.ToArray());
        }
        if (e[0] == 3) return "Macro";
        if (e[0] == 0x0D) return "Fn";
        if (e[0] == 7 && e[3] == 0x1D) return "Volume / mudo";
        return "Função do teclado";
    }
}
