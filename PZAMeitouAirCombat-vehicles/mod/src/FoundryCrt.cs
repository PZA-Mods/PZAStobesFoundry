// Stobe's Foundry by PZA (Meitou). Author: PZA. Licence: GPLv3 or later.
// 0.30.0 (user 2026-12-24: "Can the menu be somehow made to look closer to like a NarkOS app?", "But we use blue phosphor theme"): drawing the
// Foundry panel as an old-world terminal: a lit blue screen in a rusted monitor, PZA's 5 x 8 dot font. Everything it needs is in the mod's ui
// folder (tools/art/build_foundry_ui.py); NarkOS need not be installed. The dot font is a fallback font of Meitou's whose characters sit at
// U+E000 + their code, so no other text changes; a text with other letters (Russian, Chinese, Japanese) is drawn in the game's font.
using System.Numerics;
using Meitou.Game.Ui;

namespace PZA.AirCombat.Meitou;

public static class FoundryCrt
{
    public static readonly Vector4 Pale = new(0.902f, 0.929f, 1f, 1f), Green = new(0.349f, 1f, 0.451f, 1f), Dim = new(0.576f, 0.627f, 1f, 1f),
        Hot = new(1f, 0.753f, 0.478f, 1f), Ink = new(0.102f, 0.133f, 0.69f, 1f), Blue = new(0.129f, 0.169f, 0.78f, 0.94f), Off = new(0.40f, 0.45f, 0.86f, 1f);

    /// <summary>A character's cell, dots; a text's box is LineH dots high.</summary>
    public const int CellW = 6;

    static string s_folder = "";
    static bool s_font;
    public static string Left = "", Row = "", Inverse = "", Solid = "", Glass = "", InverseRow = "", Screen = "", Thin = "", Lit = "";

    public static string File(string name) => Path.Combine(s_folder, name);

    public static void Register(UiRegistration reg, string modFolder)
    {
        s_folder = Path.Combine(modFolder, "ui");
        try { s_font = reg.AddFallbackFont(File("foundry5x8.ttf")); }
        catch (Exception e) { Log.Exception("crt.font", e); }
        Log.Line(s_font ? "panel: the dot font is in" : "panel: no dot font, the game's font instead");
        var lit = new Vector4(0.9f, 0.93f, 1f, 0.24f);
        Left = reg.RegisterStyle("crt.left", new UiStyle { Text = Pale });
        // no Hover / Active colours: the game gives them to the letters too, which then fade into their box. The panel draws its own light (Lit)
        Row = reg.RegisterStyle("crt.row", new UiStyle { Text = Pale });
        Inverse = reg.RegisterStyle("crt.inverse", new UiStyle { Text = Ink, Background = Pale });
        InverseRow = reg.RegisterStyle("crt.on", new UiStyle { Text = Ink, Background = Green });
        Lit = reg.RegisterStyle("crt.lit", new UiStyle { Background = lit });
        Solid = reg.RegisterStyle("crt.solid", new UiStyle { Background = Pale });
        Screen = reg.RegisterStyle("crt.screen", new UiStyle { Background = Blue with { W = 1f } });
        Thin = reg.RegisterStyle("crt.thin", new UiStyle { Background = Dim });
        Glass = reg.RegisterStyle("crt.glass", new UiStyle { Background = Blue });
    }

    /// <summary>The dot font's code points for a text of plain characters; null when it has others (the game's font draws it then).</summary>
    public static string? Encode(string text)
    {
        var made = new char[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i] switch { '\u2014' or '\u2013' => '-', '\u2019' => '\'', '\u2026' => '.', '\u25CF' => '*', '\u25A0' => '#', '\u00A0' => ' ', var c => c };
            if (ch is < ' ' or > '~') return null;
            made[i] = (char)(0xE000 + ch);
        }
        return new string(made);
    }

    /// <summary>A text in lines of at most <paramref name="cells"/> characters, broken at spaces; a word that is longer (or a language without spaces,
    /// whose letters are about two cells wide) is cut.</summary>
    public static List<string> Wrap(string text, int cells)
    {
        var lines = new List<string>();
        int room = Math.Max(1, text.Any(ch => ch >= '\u2E80') ? cells / 2 : cells);
        string line = "";
        foreach (string w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string word = w;
            if (line.Length > 0 && line.Length + 1 + word.Length <= room) { line += " " + word; continue; }
            if (line.Length > 0) lines.Add(line);
            for (; word.Length > room; word = word[room..]) lines.Add(word[..room]);
            line = word;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    /// <summary>A dot's size on a screen <paramref name="height"/> pixels high: whole pixels from 1000 lines up (2 at 1080, 4 at 2160), else a tenth.</summary>
    public static float Dot(float height) => !float.IsFinite(height) || height < 1f ? 2f
        : height >= 1000f ? MathF.Max(2f, MathF.Round(height / 540f)) : MathF.Max(1f, MathF.Floor(height / 54f) / 10f);

    static float s_scaleFor = -1f, s_scale = 1f;
    static bool s_fits;

    /// <summary>The text scale at which the dot font's dots are <paramref name="dot"/> pixels: found by measuring (Meitou rounds a font to whole pixels an
    /// em, ten dots). False when the measured font is not ours (then the game's font writes everything).</summary>
    public static bool Calibrate(UiFrameContext c, float dot)
    {
        float key = dot + ((int)c.Mode) * 1000f;
        if (key == s_scaleFor) return s_fits;
        s_scaleFor = key;
        s_fits = false;
        float em = 10f * dot;
        s_scale = em / 13.9f;
        if (!s_font) return false;
        const string probe = "\uE04D\uE04D\uE04D\uE04D\uE04D\uE04D\uE04D\uE04D\uE04D\uE04D";
        float one = c.Measure(probe).X / 6f;
        if (one <= 0f) return s_fits = true;   // nobody draws (a headless host): the guess will do
        float lo = 0f, hi = 0f;
        for (int i = 0; i <= 24; i++)
        {
            float s = em / one * (0.9f + 0.2f * i / 24f);
            if (MathF.Abs(c.Measure(probe, scale: s).X - 6f * em) > 0.75f) continue;
            if (lo == 0f) lo = s;
            hi = s;
        }
        s_fits = lo > 0f;
        if (s_fits) s_scale = (lo + hi) / 2f;
        Log.Line($"panel: a dot is {dot:0.0} px, text scale {s_scale:0.000}{(s_fits ? "" : " (the dot font did not measure right: the game's font instead)")}");
        return s_fits;
    }

    /// <summary>A text at <paramref name="x"/>, <paramref name="y"/> (its capitals' top left), in dots font or, when it has other letters, the game's.</summary>
    public static UiNode Text(string id, string text, float x, float y, float dot, Vector4 colour, float width = 0)
    {
        string? dots = s_fits ? Encode(text) : null;
        return new UiNode(id, UiNodeKind.Label)
        {
            Style = Left, Pickable = false, Text = dots ?? text, TextColour = colour, TextScale = dots is null ? 0.55f * dot : s_scale,
            Placement = new UiPlacement(MathF.Max(width, (text.Length * CellW + 4) * dot), 13f * dot, x, y - 3f * dot),
        };
    }

    /// <summary>A button of the terminal: its text in a box <paramref name="cells"/> characters wide.</summary>
    public static UiNode Button(string id, string text, string style, Vector4? colour, float x, float y, float dot, int cells, string action, string arg, string tip, bool enabled,
        UiPointerEvents pointer = default)
    {
        string? dots = s_fits ? Encode(text) : null;
        return new UiNode(id, UiNodeKind.Button)
        {
            Style = style, Text = dots ?? text, TextColour = colour, TextScale = dots is null ? 0.55f * dot : s_scale, Action = action, Argument = arg,
            Tooltip = tip, Enabled = enabled, Pointer = pointer, Placement = new UiPlacement((cells * CellW + 1) * dot, 13f * dot, x, y - 3f * dot),
        };
    }

    public static UiNode Box(string id, string style, float x, float y, float w, float h, bool pickable = false) =>
        new(id) { Style = style, Pickable = pickable, Placement = new UiPlacement(w, h, x, y) };

    public static UiNode Picture(string id, string file, float x, float y, float w, float h, UiImageCrop? crop = null) =>
        new(id, UiNodeKind.Image) { Image = File(file), ImageCrop = crop, Pickable = false, Placement = new UiPlacement(w, h, x, y) };

    /// <summary>The monitor round a glass: its frame's borders are <see cref="FrameL"/> and so on (half dots), cut from the picture so that the corners
    /// keep their shape at any height.</summary>
    public static void Frame(List<UiNode> into, string id, float w, float h, float dot)
    {
        const float pw = 993, ph = 780, l = 165, t = 160, r = 150, b = 190;
        float u = dot / 2f, L = MathF.Round(FrameL * u), T = MathF.Round(FrameT * u), R = MathF.Round(FrameR * u), B = MathF.Round(FrameB * u);
        (float P, float S, float X, float W)[] xs = [(0, l, 0, L), (l, pw - l - r, L, w - L - R), (pw - r, r, w - R, R)];
        (float P, float S, float Y, float H)[] ys = [(0, t, 0, T), (t, ph - t - b, T, h - T - B), (ph - b, b, h - B, B)];
        for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++)
                if (i != 1 || j != 1)
                    into.Add(Picture($"{id}.f{j}{i}", "foundry_frame.png", xs[i].X, ys[j].Y, xs[i].W, ys[j].H, UiImageCrop.Pixels(xs[i].P, ys[j].P, xs[i].S, ys[j].S)));
    }

    public const float FrameL = 78, FrameT = 74, FrameR = 72, FrameB = 88;

    /// <summary>The two lines at the top of the screen while something is placed or aimed from the panel.</summary>
    public static void Banner(UiNode root, UiFrameContext c, string id, string first, string second, bool crt, bool bad)
    {
        var colour = bad ? Hot : crt ? Green : new Vector4(1f, 0.85f, 0.3f, 1f);
        if (!crt)
        {
            float y = 86;
            foreach (var (text, i) in new[] { (first, 0), (second, 1) })
            {
                var size = c.Measure(text);
                root.Children.Add(new UiNode(id + i, UiNodeKind.Label)
                {
                    Text = text, Pickable = false, TextColour = i == 0 ? colour : Pale, Placement = new UiPlacement(size.X + 8, size.Y + 4, (c.Viewport.Width - size.X) / 2, y),
                });
                y += size.Y + 6;
            }
            return;
        }
        float dot = Dot(c.Viewport.Height);
        Calibrate(c, dot);
        float w = MathF.Round((Math.Max(first.Length, second.Length) * CellW + 24) * dot), x = MathF.Round((c.Viewport.Width - w) / 2), top = MathF.Round(31 * dot);
        root.Children.Add(Box(id + "b", Glass, x, top, w, 36 * dot));
        root.Children.Add(Text(id + 0, first, x + MathF.Round((w - first.Length * CellW * dot) / 2), top + 7 * dot, dot, colour));
        root.Children.Add(Text(id + 1, second, x + MathF.Round((w - second.Length * CellW * dot) / 2), top + 21 * dot, dot, Pale));
    }
}
