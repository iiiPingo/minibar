using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Minibar
{
    static class Theme
    {
        // ---------------------------------------------------------------- palettes: Dark (default), OLED, Light (theme= in settings.ini)
        public static Palette P { get; private set; } = Palette.Dark;
        public static ThemeMode Mode => P.Mode;
        public static bool IsLight => P.Mode == ThemeMode.Light;

        public static Color Bg => P.Bg;               // page canvas
        public static Color Nav => P.Nav;             // left side menu
        public static Color Card => P.Card;           // buttons, active nav pill
        public static Color CardSoft => P.CardSoft;   // disabled button / switch off track
        public static Color CardHi => P.CardHi;       // button hover
        public static Color CardHover => P.CardHover; // button pressed
        public static Color Field => P.Field;         // inputs, icon tiles
        public static Color Border => P.Border;
        public static Color Hairline => P.Hairline;   // 1px edge round buttons (OLED, Light); empty = none (Dark)
        public static Color Text => P.Text;
        public static Color Sub => P.Sub;
        public static Color Dim => P.Dim;
        public static Color Track => P.Track;         // slider track
        public static Color Red => P.Red;
        public static Color Tile => P.Tile;           // the big cards in the lists
        public static Color TileHover => P.TileHover;
        public static Color TileEdge => P.TileEdge;
        public static Color TileEdgeHover => P.TileEdgeHover;
        public static Color Divider => P.Divider;
        public static Color FocusEdge => P.FocusEdge;
        public static Color Pill => P.Pill;           // muted status pill
        public static Color Hover => P.Hover;         // ghost chip / switch hover
        public static Color Btn => P.Btn;             // secondary button on a card
        public static Color BtnHover => P.BtnHover;
        public static Color BtnEdge => P.BtnEdge;
        public static Color BtnOff => P.BtnOff;
        public static Color Chip => P.Chip;           // filled link chip
        public static Color ChipHover => P.ChipHover;
        public static Color ChipEdge => P.ChipEdge;   // ghost chip outline
        public static Color Note => P.Note;           // the (i) note box
        public static Color NoteEdge => P.NoteEdge;
        public static Color SideCard => P.SideCard;   // update card in the side menu
        public static Color SideEdge => P.SideEdge;
        public static Color SideLine => P.SideLine;
        public static Color NavHover => P.NavHover;
        public static Color Bar => P.Bar;             // battery bar track
        public static Color Knob => P.Knob;           // ring round the brightness knob
        public static Color Shadow => P.Shadow;
        public static Color MenuBack => P.MenuBack;
        public static Color MenuHi => P.MenuHi;
        public static Color MenuSep => P.MenuSep;
        public static Color TopHighlight => P.TopHighlight;

        // Default dark ink for bright accents; OnAccent adapts automatically if a dark custom accent is chosen
        public static readonly Color Ink = Color.FromArgb(22, 22, 22);
        static readonly Color LightInk = Color.FromArgb(250, 249, 247);
        public static Color OnAccent => InkFor(Accent);

        // accent colour: honey by default, changeable in Settings
        public static readonly Color DefaultAccent = Color.FromArgb(242, 193, 78);   // #F2C14E
        public static Color Accent { get; private set; } = DefaultAccent;
        public static bool IsDefaultAccent => Accent.ToArgb() == DefaultAccent.ToArgb();
        public static Color AccentHover { get; private set; } = Mix(DefaultAccent, Color.White, 0.22f);
        public static Color AccentSoft { get; private set; } = Color.FromArgb(40, DefaultAccent);

        // Accent used as text or a thin glyph: guaranteed readable on Dark, OLED, and Warm Light across all presets & custom colors
        public static Color AccentText
        {
            get
            {
                if (!IsLight)
                {
                    if (ContrastRatio(Accent, Tile) >= 3.2 && ContrastRatio(Accent, Bg) >= 3.2)
                        return Accent; // keeps exact Accent for Honey and all presets on Dark/OLED
                    for (int step = 1; step <= 20; step++)
                    {
                        var c = Mix(Accent, Color.White, step * 0.05f);
                        if (ContrastRatio(c, Tile) >= 4.5 && ContrastRatio(c, Bg) >= 4.5) return c;
                    }
                    return LightInk;
                }
                else
                {
                    var baseDark = Mix(Accent, Color.Black, 0.45f);
                    if (ContrastRatio(baseDark, Tile) >= 4.2 && ContrastRatio(baseDark, Bg) >= 3.6)
                        return baseDark;
                    for (int step = 1; step <= 20; step++)
                    {
                        var c = Mix(baseDark, Color.Black, step * 0.05f);
                        if (ContrastRatio(c, Tile) >= 4.5 && ContrastRatio(c, Bg) >= 4.0) return c;
                    }
                    return Text;
                }
            }
        }

        public static double RelativeLuminance(Color c)
        {
            double Ch(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
        }

        public static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelativeLuminance(a), l2 = RelativeLuminance(b);
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }

        public static Color InkFor(Color fill) =>
            ContrastRatio(fill, Ink) >= ContrastRatio(fill, LightInk) ? Ink : LightInk;

        public static ThemeMode ParseMode(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "oled": return ThemeMode.Oled;
                case "light": return ThemeMode.Light;
                default: return ThemeMode.Dark;
            }
        }

        public static string ModeName(ThemeMode m) => m == ThemeMode.Oled ? "oled" : m == ThemeMode.Light ? "light" : "dark";

        public static void SetMode(ThemeMode m)
        {
            P = Palette.For(m);
            Surface.ClearCaches();
        }

        // a control's colour under the old palette -> the same role under the current one (for live switching)
        public static Color Remap(Color c, Palette from, Color accentTextBefore)
        {
            if (c.IsEmpty || c.A < 255) return c;
            int v = c.ToArgb();
            if (v == from.Bg.ToArgb()) return Bg;
            if (v == from.Nav.ToArgb()) return Nav;
            if (v == from.Text.ToArgb()) return Text;
            if (v == from.Sub.ToArgb()) return Sub;
            if (v == from.Dim.ToArgb()) return Dim;
            if (v == from.Field.ToArgb()) return Field;
            if (v == from.Red.ToArgb()) return Red;
            if (v == accentTextBefore.ToArgb()) return AccentText;
            return c;
        }

        // Windows 11 title bar: dark or light caption buttons, caption and border colours
        public static void ApplyTitleBar(IntPtr h, Color? darkCaption = null)
        {
            if (h == IntPtr.Zero) return;
            try
            {
                int dark = IsLight ? 0 : 1;
                Dwm(h, 20, ref dark, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
                int cap, border;
                switch (Mode)
                {
                    case ThemeMode.Oled: cap = 0x000000; border = ColorRef(Hairline); break;   // black caption, #1F1F24 outline
                    case ThemeMode.Light: cap = ColorRef(darkCaption ?? Nav); border = ColorRef(Hairline); break; // warm stone caption + #D6CFC3 border
                    default: cap = ColorRef(darkCaption ?? Nav); border = unchecked((int)0xFFFFFFFF); break;      // Dark: as before, system border
                }
                Dwm(h, 35, ref cap, 4);               // DWMWA_CAPTION_COLOR
                Dwm(h, 34, ref border, 4);            // DWMWA_BORDER_COLOR
                int text = IsLight ? ColorRef(Text) : unchecked((int)0xFFFFFFFF);  // DWMWA_TEXT_COLOR
                Dwm(h, 36, ref text, 4);
            }
            catch { }
        }

        public static void ApplyPopupChrome(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            try
            {
                int round = 2; // DWMWCP_ROUND
                Dwm(h, 33, ref round, 4);
                int border = ColorRef(Hairline != Color.Empty ? Hairline : Border);
                Dwm(h, 34, ref border, 4);
            }
            catch { }
        }

        [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")] static extern int Dwm(IntPtr h, int attr, ref int value, int size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

        // the family colours (the same swatches every app offers)
        public static readonly Color[] Presets =
        {
            DefaultAccent,                      // honey
            Color.FromArgb(217, 154, 98),       // Echoa cocoa
            Color.FromArgb(76, 168, 255),       // blue
            Color.FromArgb(61, 219, 176),       // mint
            Color.FromArgb(95, 208, 104),       // Juice green
            Color.FromArgb(255, 138, 61),       // Pulp tangerine
            Color.FromArgb(208, 100, 74),       // Pour terracotta
            Color.FromArgb(242, 95, 92),        // cherry red
            Color.FromArgb(255, 92, 158),       // Fizz pink
            Color.FromArgb(176, 124, 255),      // ube
            Color.FromArgb(200, 200, 200),      // silver
        };

        public static void SetAccent(Color c)
        {
            c = Color.FromArgb(255, c.R, c.G, c.B);
            bool changed = c.ToArgb() != Accent.ToArgb();
            Accent = c;
            AccentHover = Mix(c, Color.White, 0.22f);
            AccentSoft = Color.FromArgb(40, c);
            if (changed)
            {
                ClearLogoCache();
                Surface.ClearCaches();
            }
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = t < 0f ? 0f : (t > 1f ? 1f : t);
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static string Hex(Color c) => "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");

        public static bool TryHex(string s, out Color c)
        {
            c = DefaultAccent;
            s = (s ?? "").Trim().TrimStart('#');
            if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out int v)) return false;
            c = Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
            return true;
        }

        public static readonly string IconFont = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
        static readonly string UiFamily = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        static readonly string UiSemiFamily = FontExists("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold"
            : FontExists("Segoe UI Semibold") ? "Segoe UI Semibold" : null;
        static readonly string UiDisplaySemi = FontExists("Segoe UI Variable Display Semibold") ? "Segoe UI Variable Display Semibold" : null;

        // Lexend (built into the exe): Medium for normal text, Bold for names, headings and buttons
        public static Font Ui(float size) => AppFonts.Make(AppFonts.Medium, size, false) ?? new Font(UiFamily, size);
        public static Font UiSemi(float size) => AppFonts.Make(AppFonts.Bold, size, true)
            ?? (UiSemiFamily != null ? new Font(UiSemiFamily, size) : new Font(UiFamily, size, FontStyle.Bold));
        public static Font UiTitle(float size) => AppFonts.Make(AppFonts.Bold, size, true)
            ?? (UiDisplaySemi != null ? new Font(UiDisplaySemi, size) : UiSemi(size));

        // Segoe Fluent Icons / MDL2 glyphs
        public const string GInfo = "\uE946", GPlay = "\uE768", GStop = "\uE71A", GFolder = "\uE8B7", GData = "\uE8F1", GLog = "\uE8A5",
            GSearch = "\uE721", GWarn = "\uE7BA", GRefresh = "\uE72C", GApps = "\uE71D", GSettings = "\uE713";

        static bool FontExists(string name)
        {
            try { using (var f = new Font(name, 10)) return f.Name == name; } catch { return false; }
        }

        public static void DrawIcon(Graphics g, Image img, Rectangle r, float opacity)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (opacity >= 0.999f) { g.DrawImage(img, r); return; }
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                g.DrawImage(img, r, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
            }
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d < 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, Color c, float rad) => Surface.FillRound(g, r, c, rad);

        public static void Stroke(Graphics g, RectangleF r, Color c, float rad, float w = 1) => Surface.StrokeRound(g, r, c, rad, w);

        public static void Disc(Graphics g, PointF c, float r, Color col)
        {
            if (r <= 0f || col.A == 0) return;
            g.FillEllipse(Surface.Brush(col), c.X - r, c.Y - r, 2 * r, 2 * r);
        }

        // ---------------------------------------------------------------- Accent-following 4x in-app logo & live window/taskbar icon
        // Honey default keeps Minibar's exact stocked-minibar gradient (#26262B -> #0E0E10) and family bottles;
        // other/custom accents blend LogoA = Mix(accent, Black, 0.55f) to LogoB = Mix(accent, White, 0.08f) with crisp white glyph.
        static readonly Dictionary<int, Bitmap> logoCache = new Dictionary<int, Bitmap>();
        static readonly Dictionary<long, Bitmap> glyphCache = new Dictionary<long, Bitmap>();
        static Icon appIcon;
        static readonly List<Icon> retiredIcons = new List<Icon>();

        static readonly Color[] FamilyBottles =
        {
            Color.FromArgb(0x5F, 0xD0, 0x68), // Juice
            Color.FromArgb(0xD0, 0x64, 0x4A), // Pour
            Color.FromArgb(0xFF, 0x5C, 0x9E), // Fizz
            Color.FromArgb(0xFF, 0x8A, 0x3D), // Pulp
            Color.FromArgb(0xD9, 0x9A, 0x62), // Echoa
        };

        public static Color LogoA => IsDefaultAccent ? Color.FromArgb(0x26, 0x26, 0x2B) : Mix(Accent, Color.Black, 0.55f);
        public static Color LogoB => IsDefaultAccent ? Color.FromArgb(0x0E, 0x0E, 0x10) : Mix(Accent, Color.White, 0.08f);

        static void ClearLogoCache()
        {
            foreach (var b in logoCache.Values) b.Dispose();
            logoCache.Clear();
            if (appIcon != null)
            {
                retiredIcons.Add(appIcon);
                while (retiredIcons.Count > 4)
                {
                    try { retiredIcons[0].Dispose(); } catch { }
                    retiredIcons.RemoveAt(0);
                }
                appIcon = null;
            }
        }

        public static Icon AppIcon
        {
            get
            {
                if (appIcon != null) return appIcon;
                try
                {
                    if (IsDefaultAccent)
                    {
                        using (var st = typeof(Theme).Assembly.GetManifestResourceStream("minibar.ico"))
                            if (st != null) { appIcon = new Icon(st); return appIcon; }
                    }
                    var bmp = GetLogoBitmap(64);
                    IntPtr hIcon = bmp.GetHicon();
                    try
                    {
                        using (var tmp = Icon.FromHandle(hIcon))
                            appIcon = (Icon)tmp.Clone();
                    }
                    finally { DestroyIcon(hIcon); }
                }
                catch { appIcon = SystemIcons.Application; }
                return appIcon;
            }
        }

        public static void DrawLogo(Graphics g, RectangleF r)
        {
            int px = Math.Max(16, (int)Math.Round(Math.Max(r.Width, r.Height)));
            try
            {
                var bmp = GetLogoBitmap(px);
                var old = g.InterpolationMode;
                var oldOff = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(bmp, r);
                g.PixelOffsetMode = oldOff;
                g.InterpolationMode = old;
            }
            catch { Fill(g, r, Card, r.Width * 0.24f); }
        }

        // Clean monochrome stocked-minibar glyph at 4x for the Tonic sidebar toggle button
        public static void DrawGlyph(Graphics g, RectangleF r, Color color)
        {
            int px = Math.Max(16, (int)Math.Round(Math.Max(r.Width, r.Height)));
            long key = ((long)px << 32) | (uint)color.ToArgb();
            if (!glyphCache.TryGetValue(key, out var bmp))
            {
                if (glyphCache.Count >= 32)
                {
                    foreach (var v in glyphCache.Values) v.Dispose();
                    glyphCache.Clear();
                }
                bmp = RenderMonochromeGlyph(px, color);
                glyphCache[key] = bmp;
            }
            var old = g.InterpolationMode;
            var oldOff = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(bmp, r);
            g.PixelOffsetMode = oldOff;
            g.InterpolationMode = old;
        }

        static Bitmap GetLogoBitmap(int size)
        {
            if (logoCache.TryGetValue(size, out var cached)) return cached;
            if (logoCache.Count >= 24)
            {
                foreach (var v in logoCache.Values) v.Dispose();
                logoCache.Clear();
            }
            var bmp = RenderLogo4x(size);
            logoCache[size] = bmp;
            return bmp;
        }

        static void DrawBottle(Graphics g, Brush brush, float n, float x0, float x1, float bodyTop, float bottom, float neckW, float neckTop, float rad)
        {
            float cx = (x0 + x1) * 0.5f;
            using (var body = Round(new RectangleF(x0 * n, bodyTop * n, (x1 - x0) * n, (bottom - bodyTop) * n), rad * n))
                g.FillPath(brush, body);
            var shoulder = new[]
            {
                new PointF((x0 + 0.005f) * n, (bodyTop + rad * 0.9f) * n),
                new PointF((cx - neckW * 0.5f) * n, (bodyTop - 0.07f) * n),
                new PointF((cx + neckW * 0.5f) * n, (bodyTop - 0.07f) * n),
                new PointF((x1 - 0.005f) * n, (bodyTop + rad * 0.9f) * n),
            };
            g.FillPolygon(brush, shoulder);
            using (var neck = Round(new RectangleF((cx - neckW * 0.5f) * n, neckTop * n, neckW * n, (bodyTop - neckTop + 0.01f) * n), neckW * n * 0.3f))
                g.FillPath(brush, neck);
        }

        static Bitmap RenderLogo4x(int size)
        {
            int n = size * 4;
            bool small = size < 24;
            bool def = IsDefaultAccent;
            Color a = LogoA, b = LogoB;

            using (var hi = new Bitmap(n, n, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(hi))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    using (var tilePath = Round(new RectangleF(0, 0, n, n), 0.24f * n))
                    using (var grad = new LinearGradientBrush(new PointF(-1, -1), new PointF(n + 1, n + 1), a, b) { WrapMode = WrapMode.TileFlipXY })
                    {
                        g.FillPath(grad, tilePath);
                    }

                    // Stocked minibar cabinet (exact geometry from logo/logos.py paint_fridge / glyph_fridge)
                    float fr = small ? 0.07f : 0.055f;
                    Color interior = def ? Color.FromArgb(22, 22, 26) : Mix(a, b, 0.32f);

                    using (var white = new SolidBrush(Color.White))
                    using (var darkIn = new SolidBrush(interior))
                    {
                        using (var cab = Round(new RectangleF(0.20f * n, 0.14f * n, 0.60f * n, 0.70f * n), 0.08f * n))
                            g.FillPath(white, cab);
                        using (var win = Round(new RectangleF((0.20f + fr) * n, (0.14f + fr) * n, (0.60f - 2f * fr) * n, (0.58f - fr) * n), 0.04f * n))
                            g.FillPath(darkIn, win);

                        g.FillRectangle(white, 0.25f * n, 0.45f * n, 0.50f * n, 0.025f * n);

                        var spots = small
                            ? new[] { Tuple.Create(0.37f, 0.24f, 0.45f), Tuple.Create(0.63f, 0.22f, 0.45f), Tuple.Create(0.50f, 0.53f, 0.68f) }
                            : new[]
                            {
                                Tuple.Create(0.33f, 0.24f, 0.45f), Tuple.Create(0.45f, 0.20f, 0.45f),
                                Tuple.Create(0.57f, 0.27f, 0.45f), Tuple.Create(0.67f, 0.22f, 0.45f),
                                Tuple.Create(0.42f, 0.53f, 0.68f)
                            };
                        float bw = small ? 0.12f : 0.075f;
                        for (int i = 0; i < spots.Length; i++)
                        {
                            var sp = spots[i];
                            Color bc = def ? FamilyBottles[i % FamilyBottles.Length] : Color.White;
                            using (var bb = new SolidBrush(bc))
                                DrawBottle(g, bb, n, sp.Item1 - bw * 0.5f, sp.Item1 + bw * 0.5f, sp.Item2 + 0.08f, sp.Item3, bw * 0.4f, sp.Item2, 0.02f);
                        }
                        if (!small)
                        {
                            Color canCol = def ? FamilyBottles[4] : Color.White;
                            using (var cb = new SolidBrush(canCol))
                            using (var can = Round(new RectangleF(0.55f * n, 0.55f * n, 0.10f * n, 0.13f * n), 0.015f * n))
                                g.FillPath(cb, can);
                            using (var drw = Round(new RectangleF(0.30f * n, 0.765f * n, 0.40f * n, 0.02f * n), 0.01f * n))
                                g.FillPath(darkIn, drw);
                        }
                    }

                    // Subtle 1px inner top rim on the squircle
                    using (var rimPen = new Pen(Color.FromArgb(45, 255, 255, 255), Math.Max(2f, n * 0.018f)))
                    using (var rimPath = Round(new RectangleF(n * 0.01f, n * 0.01f, n * 0.98f, n * 0.98f), 0.23f * n))
                        g.DrawPath(rimPen, rimPath);
                }

                return Downsample(hi, size);
            }
        }

        static Bitmap RenderMonochromeGlyph(int size, Color color)
        {
            int n = size * 4;
            using (var hi = new Bitmap(n, n, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(hi))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    float fr = 0.065f;
                    using (var fg = new SolidBrush(color))
                    {
                        // Outer cabinet frame + shelf + bottles, keeping interior cutouts truly transparent via CompositingMode
                        using (var cab = Round(new RectangleF(0.16f * n, 0.10f * n, 0.68f * n, 0.80f * n), 0.09f * n))
                            g.FillPath(fg, cab);

                        g.CompositingMode = CompositingMode.SourceCopy;
                        using (var clear = new SolidBrush(Color.Transparent))
                        {
                            using (var win = Round(new RectangleF((0.16f + fr) * n, (0.10f + fr) * n, (0.68f - 2f * fr) * n, 0.58f * n), 0.045f * n))
                                g.FillPath(clear, win);
                            using (var drw = Round(new RectangleF(0.28f * n, 0.80f * n, 0.44f * n, 0.026f * n), 0.013f * n))
                                g.FillPath(clear, drw);
                        }
                        g.CompositingMode = CompositingMode.SourceOver;

                        g.FillRectangle(fg, 0.21f * n, 0.44f * n, 0.58f * n, 0.032f * n);
                        DrawBottle(g, fg, n, 0.27f, 0.36f, 0.29f, 0.44f, 0.036f, 0.21f, 0.02f);
                        DrawBottle(g, fg, n, 0.41f, 0.50f, 0.26f, 0.44f, 0.036f, 0.19f, 0.02f);
                        DrawBottle(g, fg, n, 0.55f, 0.64f, 0.30f, 0.44f, 0.036f, 0.22f, 0.02f);
                        DrawBottle(g, fg, n, 0.32f, 0.42f, 0.56f, 0.72f, 0.040f, 0.49f, 0.02f);
                        using (var can = Round(new RectangleF(0.50f * n, 0.55f * n, 0.13f * n, 0.17f * n), 0.02f * n))
                            g.FillPath(fg, can);
                    }
                }
                return Downsample(hi, size);
            }
        }

        static Bitmap Downsample(Bitmap hi, int size)
        {
            var outb = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(outb))
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawImage(hi, new Rectangle(0, 0, size, size), 0, 0, hi.Width, hi.Height, GraphicsUnit.Pixel, ia);
            }
            return outb;
        }
    }

    enum ThemeMode { Dark, Oled, Light }

    // every colour the UI draws with, per theme. Dark keeps the original token values.
    sealed class Palette
    {
        public ThemeMode Mode;
        public Color Bg, Nav, Card, CardSoft, CardHi, CardHover, Field, Border, Hairline, Text, Sub, Dim, Track, Red,
            Tile, TileHover, TileEdge, TileEdgeHover, Divider, FocusEdge, Pill, Hover, Btn, BtnHover, BtnEdge, BtnOff,
            Chip, ChipHover, ChipEdge, Note, NoteEdge, SideCard, SideEdge, SideLine, NavHover, Bar, Knob, Shadow,
            MenuBack, MenuHi, MenuSep, TopHighlight;

        static Color G(int v) => Color.FromArgb(v, v, v);
        static Color H(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        public static readonly Palette Dark = new Palette
        {
            Mode = ThemeMode.Dark,
            Bg = G(32), Nav = G(27), Card = G(45), CardSoft = G(39), CardHi = G(52), CardHover = G(58), Field = G(52), Border = G(62),
            Hairline = Color.Empty, Text = G(242), Sub = G(170), Dim = G(120), Track = G(88), Red = Color.FromArgb(240, 96, 96),
            Tile = G(43), TileHover = G(47), TileEdge = G(56), TileEdgeHover = G(66), Divider = G(54), FocusEdge = G(78),
            Pill = G(52), Hover = G(58), Btn = G(56), BtnHover = G(66), BtnEdge = G(70), BtnOff = G(50),
            Chip = G(54), ChipHover = G(70), ChipEdge = G(64), Note = G(36), NoteEdge = G(60),
            SideCard = G(34), SideEdge = G(50), SideLine = G(48), NavHover = G(36), Bar = G(58), Knob = G(69),
            Shadow = Color.FromArgb(18, 0, 0, 0), MenuBack = G(40), MenuHi = G(60), MenuSep = G(64), TopHighlight = G(68),
        };

        // Pure black OLED canvas, #131316 obsidian raised cards, #1F1F24 edges
        public static readonly Palette Oled = new Palette
        {
            Mode = ThemeMode.Oled,
            Bg = H(0x000000), Nav = H(0x000000), Card = H(0x131316), CardSoft = H(0x0D0D10), CardHi = H(0x1A1A1E), CardHover = H(0x202026),
            Field = H(0x131316), Border = H(0x1F1F24), Hairline = H(0x1F1F24), Text = G(242), Sub = G(170), Dim = G(120), Track = H(0x2A2A30),
            Red = Color.FromArgb(240, 96, 96),
            Tile = H(0x131316), TileHover = H(0x18181D), TileEdge = H(0x1F1F24), TileEdgeHover = H(0x2E2E36), Divider = H(0x1F1F24), FocusEdge = H(0x3A3A42),
            Pill = H(0x131316), Hover = H(0x1A1A1E), Btn = H(0x131316), BtnHover = H(0x1C1C21), BtnEdge = H(0x1F1F24), BtnOff = H(0x0D0D10),
            Chip = H(0x131316), ChipHover = H(0x202026), ChipEdge = H(0x1F1F24), Note = H(0x131316), NoteEdge = H(0x1F1F24),
            SideCard = H(0x131316), SideEdge = H(0x1F1F24), SideLine = H(0x1F1F24), NavHover = H(0x111114), Bar = H(0x1F1F24), Knob = H(0x2A2A30),
            Shadow = Color.FromArgb(0, 0, 0, 0), MenuBack = H(0x131316), MenuHi = H(0x1F1F25), MenuSep = H(0x1F1F24), TopHighlight = H(0x2C2C34),
        };

        // Warm Light-Beige / Stone (matching Echoa): canvas #EAE5DC, nav #E2DCD1, cards/rows #F4F0E8, hover #EFEAE0,
        // borders #D6CFC3, top card highlight #FCF9F4, ink #1E1B18, muted #6B6359
        public static readonly Palette Light = new Palette
        {
            Mode = ThemeMode.Light,
            Bg = H(0xEAE5DC), Nav = H(0xE2DCD1), Card = H(0xF4F0E8), CardSoft = H(0xE3DDD2), CardHi = H(0xEFEAE0), CardHover = H(0xE5DFD3),
            Field = H(0xF4F0E8), Border = H(0xD6CFC3), Hairline = H(0xD6CFC3), Text = H(0x1E1B18), Sub = H(0x6B6359), Dim = H(0x7D7468), Track = H(0xCBC3B6),
            Red = H(0xC42B1C),
            Tile = H(0xF4F0E8), TileHover = H(0xEFEAE0), TileEdge = H(0xD6CFC3), TileEdgeHover = H(0xC2BAAF), Divider = H(0xDFD9CE), FocusEdge = H(0x9C9387),
            Pill = H(0xE6E0D4), Hover = H(0xEFEAE0), Btn = H(0xEFEAE0), BtnHover = H(0xE4DDD0), BtnEdge = H(0xD6CFC3), BtnOff = H(0xEAE5DC),
            Chip = H(0xEAE5DC), ChipHover = H(0xDFD8CB), ChipEdge = H(0xD6CFC3), Note = H(0xF4F0E8), NoteEdge = H(0xD6CFC3),
            SideCard = H(0xF4F0E8), SideEdge = H(0xD6CFC3), SideLine = H(0xD6CFC3), NavHover = H(0xD8D1C5), Bar = H(0xD6CFC3), Knob = H(0xFCF9F4),
            Shadow = Color.FromArgb(12, 30, 27, 24), MenuBack = H(0xF4F0E8), MenuHi = H(0xE6E0D4), MenuSep = H(0xD6CFC3), TopHighlight = H(0xFCF9F4),
        };

        public static Palette For(ThemeMode m) => m == ThemeMode.Oled ? Oled : m == ThemeMode.Light ? Light : Dark;
    }

    // ---------------------------------------------------------------- Lexend, built into the exe (nothing installed on the PC)
    static class AppFonts
    {
        public static FontFamily Medium, Bold;
        static readonly System.Drawing.Text.PrivateFontCollection[] pfc =
            { new System.Drawing.Text.PrivateFontCollection(), new System.Drawing.Text.PrivateFontCollection() };

        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr pb, uint cb, IntPtr pdv, ref uint pcFonts);

        static AppFonts()
        {
            try
            {
                bool windows = Environment.OSVersion.Platform == PlatformID.Win32NT;
                var names = new[] { "fonts.Lexend-Medium.ttf", "fonts.Lexend-Bold.ttf" };
                for (int i = 0; i < names.Length; i++)
                {
                    byte[] data;
                    using (var st = typeof(AppFonts).Assembly.GetManifestResourceStream(names[i]))
                    {
                        if (st == null) return;
                        data = new byte[st.Length];
                        int read = 0;
                        while (read < data.Length) { int n = st.Read(data, read, data.Length - read); if (n <= 0) break; read += n; }
                    }
                    IntPtr mem = Marshal.AllocCoTaskMem(data.Length);
                    Marshal.Copy(data, 0, mem, data.Length);
                    pfc[i].AddMemoryFont(mem, data.Length);
                    if (windows)
                    {
                        uint count = 0;
                        if (AddFontMemResourceEx(mem, (uint)data.Length, IntPtr.Zero, ref count) == IntPtr.Zero) return;
                    }
                }
                if (pfc[0].Families.Length == 0 || pfc[1].Families.Length == 0) return;
                Medium = pfc[0].Families[0];
                Bold = pfc[1].Families[0];
            }
            catch { Medium = Bold = null; }
        }

        public static void UseInstalled(string medium, string bold)
        {
            try { Medium = new FontFamily(medium); Bold = new FontFamily(bold); } catch { }
        }

        public static Font Make(FontFamily f, float size, bool bold)
        {
            if (f == null) return null;
            try
            {
                var want = bold ? FontStyle.Bold : FontStyle.Regular;
                var other = bold ? FontStyle.Regular : FontStyle.Bold;
                var style = f.IsStyleAvailable(want) ? want : f.IsStyleAvailable(other) ? other : (FontStyle?)null;
                return style == null ? null : new Font(f, size, style.Value);
            }
            catch { return null; }
        }
    }

    // ---------------------------------------------------------------- Custom Menus (Menus.Make + RoundRenderer)
    // Single spring-gliding rounded hover highlight pill (with subtle 1px top rim) tracking smoothly between rows.
    static class Menus
    {
        public static ContextMenuStrip Make(float scale = 1f)
        {
            int S(float v) => (int)Math.Round(v * scale);
            var renderer = new RoundRenderer(scale);
            var menu = new ContextMenuStrip
            {
                Renderer = renderer,
                Font = Theme.Ui(9.75f),
                ShowImageMargin = false,
                Padding = new Padding(S(5), S(5), S(5), S(5)),
                BackColor = Theme.MenuBack,
                ForeColor = Theme.Text
            };
            menu.HandleCreated += (o, e) => Theme.ApplyPopupChrome(menu.Handle);
            menu.Opening += (o, e) =>
            {
                menu.BackColor = Theme.MenuBack;
                renderer.ResetPill();
                if (menu.IsHandleCreated) Theme.ApplyPopupChrome(menu.Handle);
                foreach (ToolStripItem it in menu.Items)
                {
                    it.ForeColor = it.Enabled ? Theme.Text : Theme.Dim;
                    if (it is ToolStripMenuItem mi) mi.Padding = new Padding(S(8), S(5), S(8), S(5));
                }
            };
            menu.Closed += (o, e) =>
            {
                renderer.ResetPill();
                Motion.StopForWindow(menu);
            };
            return menu;
        }
    }

    class DarkColors : ProfessionalColorTable
    {
        static Color Back => Theme.MenuBack;
        static Color Hi => Theme.MenuHi;
        public override Color ToolStripDropDownBackground => Back;
        public override Color ImageMarginGradientBegin => Back;
        public override Color ImageMarginGradientMiddle => Back;
        public override Color ImageMarginGradientEnd => Back;
        public override Color MenuBorder => Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Color.Transparent;
        public override Color MenuItemSelectedGradientBegin => Color.Transparent;
        public override Color MenuItemSelectedGradientEnd => Color.Transparent;
        public override Color MenuItemPressedGradientBegin => Hi;
        public override Color MenuItemPressedGradientEnd => Hi;
        public override Color SeparatorDark => Theme.MenuSep;
        public override Color SeparatorLight => Back;
    }

    class RoundRenderer : ToolStripProfessionalRenderer
    {
        readonly float s;
        readonly SpringFloat pillY = new SpringFloat(34f, 0.3f);
        readonly SpringFloat pillH = new SpringFloat(34f, 0.3f);
        readonly TweenFloat pillAlpha = new TweenFloat(110f);
        bool hasTarget;

        int S(float v) => (int)Math.Round(v * s);

        public RoundRenderer(float scale = 1f) : base(new DarkColors())
        {
            s = scale;
            RoundedEdges = false;
        }

        public void ResetPill()
        {
            hasTarget = false;
            pillAlpha.Snap(0f);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, e.ToolStrip.Width, e.ToolStrip.Height);
            Color top = Theme.IsLight ? Theme.Mix(Theme.MenuBack, Theme.TopHighlight, 0.5f) : Theme.Mix(Theme.MenuBack, Color.White, 0.03f);
            Color bot = Theme.Mix(Theme.MenuBack, Color.Black, Theme.IsLight ? 0.02f : 0.06f);
            Surface.FillVGrad(g, r, top, bot, 0f);

            // Track active hovered item for the single spring-gliding highlight pill
            ToolStripItem hot = null;
            foreach (ToolStripItem it in e.ToolStrip.Items)
            {
                if (it.Selected && it.Enabled && !(it is ToolStripSeparator)) { hot = it; break; }
            }

            if (hot != null)
            {
                float ty = hot.Bounds.Y + S(1);
                float th = Math.Max(S(20), hot.Bounds.Height - S(2));
                if (!hasTarget)
                {
                    hasTarget = true;
                    pillY.Snap(ty);
                    pillH.Snap(th);
                }
                float cy = pillY.Update(ty, e.ToolStrip);
                float ch = pillH.Update(th, e.ToolStrip);
                float alpha = pillAlpha.Update(1f, 110f, e.ToolStrip);
                DrawHoverPill(g, e.ToolStrip.Width, cy, ch, alpha);
            }
            else if (hasTarget)
            {
                float alpha = pillAlpha.Update(0f, 95f, e.ToolStrip);
                if (alpha > 0.02f)
                    DrawHoverPill(g, e.ToolStrip.Width, pillY.Value, pillH.Value, alpha);
                else
                    hasTarget = false;
            }
        }

        void DrawHoverPill(Graphics g, int stripW, float y, float h, float alpha)
        {
            int padX = S(5);
            var pr = new RectangleF(padX, y, Math.Max(S(20), stripW - padX * 2), h);
            Color hi = Color.FromArgb((int)Math.Round(255 * Motion.Clamp01(alpha)), Theme.MenuHi);
            Surface.FillRound(g, pr, hi, S(6));
            Color rim = Theme.IsLight
                ? Color.FromArgb((int)(190 * alpha), Theme.TopHighlight)
                : Color.FromArgb((int)(28 * alpha), 255, 255, 255);
            Surface.DrawTopRim(g, pr, S(6), rim, s);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            // Drawn as a single spring-gliding pill in OnRenderToolStripBackground
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            var g = e.Graphics;
            int y = e.Item.Height / 2;
            g.DrawLine(Surface.Pen(Theme.MenuSep, Math.Max(1f, s)), S(10), y, e.Item.Width - S(10), y);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var g = e.Graphics;
            Color edge = Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.Border;
            g.DrawRectangle(Surface.Pen(edge, Math.Max(1f, s)), 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Dim;
            base.OnRenderItemText(e);
        }
    }

    class DarkRenderer : RoundRenderer
    {
        public DarkRenderer() : base(1f) { }
    }
}
