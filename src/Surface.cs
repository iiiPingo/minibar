using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Minibar
{
    // Tactile materiality helpers: cached brushes, pens, anti-banded vertical gradients, and reusable paths.
    // ThreadStatic caches ensure zero cross-thread GDI contention and zero steady-state allocations.
    static class Surface
    {
        struct GradKey : IEquatable<GradKey>
        {
            public int H, TopArgb, BotArgb;
            public bool Equals(GradKey o) => H == o.H && TopArgb == o.TopArgb && BotArgb == o.BotArgb;
            public override bool Equals(object obj) => obj is GradKey g && Equals(g);
            public override int GetHashCode() => (H * 397) ^ TopArgb ^ (BotArgb * 17);
        }

        struct PathKey : IEquatable<PathKey>
        {
            public int W10, H10, R10;
            public bool Equals(PathKey o) => W10 == o.W10 && H10 == o.H10 && R10 == o.R10;
            public override bool Equals(object obj) => obj is PathKey p && Equals(p);
            public override int GetHashCode() => (W10 * 73856093) ^ (H10 * 19349663) ^ R10;
        }

        struct PenKey : IEquatable<PenKey>
        {
            public int Argb, W10;
            public bool Equals(PenKey o) => Argb == o.Argb && W10 == o.W10;
            public override bool Equals(object obj) => obj is PenKey p && Equals(p);
            public override int GetHashCode() => (Argb * 397) ^ W10;
        }

        [ThreadStatic] static Dictionary<int, SolidBrush> solidCache;
        [ThreadStatic] static Dictionary<PenKey, Pen> penCache;
        [ThreadStatic] static Dictionary<GradKey, LinearGradientBrush> gradCache;
        [ThreadStatic] static Dictionary<PathKey, GraphicsPath> pathCache;

        const int MaxCacheEntries = 256;

        public static void ClearCaches()
        {
            if (solidCache != null) { foreach (var v in solidCache.Values) v.Dispose(); solidCache.Clear(); }
            if (penCache != null) { foreach (var v in penCache.Values) v.Dispose(); penCache.Clear(); }
            if (gradCache != null) { foreach (var v in gradCache.Values) v.Dispose(); gradCache.Clear(); }
            if (pathCache != null) { foreach (var v in pathCache.Values) v.Dispose(); pathCache.Clear(); }
        }

        public static SolidBrush Brush(Color c)
        {
            if (solidCache == null) solidCache = new Dictionary<int, SolidBrush>();
            int k = c.ToArgb();
            if (solidCache.TryGetValue(k, out var b)) return b;
            if (solidCache.Count >= MaxCacheEntries)
            {
                foreach (var v in solidCache.Values) v.Dispose();
                solidCache.Clear();
            }
            b = new SolidBrush(c);
            solidCache[k] = b;
            return b;
        }

        public static Pen Pen(Color c, float width = 1f)
        {
            if (penCache == null) penCache = new Dictionary<PenKey, Pen>();
            var k = new PenKey { Argb = c.ToArgb(), W10 = Math.Max(1, (int)Math.Round(width * 10f)) };
            if (penCache.TryGetValue(k, out var p)) return p;
            if (penCache.Count >= MaxCacheEntries)
            {
                foreach (var v in penCache.Values) v.Dispose();
                penCache.Clear();
            }
            p = new Pen(c, k.W10 / 10f);
            penCache[k] = p;
            return p;
        }

        // Origin-aligned vertical gradient with 2px overshoot + TileFlipXY so GDI+ never bands or wraps 1px at edges
        static LinearGradientBrush VGrad(int h, Color top, Color bot)
        {
            if (gradCache == null) gradCache = new Dictionary<GradKey, LinearGradientBrush>();
            int hh = Math.Max(2, h);
            var k = new GradKey { H = hh, TopArgb = top.ToArgb(), BotArgb = bot.ToArgb() };
            if (gradCache.TryGetValue(k, out var lg)) return lg;
            if (gradCache.Count >= MaxCacheEntries)
            {
                foreach (var v in gradCache.Values) v.Dispose();
                gradCache.Clear();
            }
            lg = new LinearGradientBrush(new PointF(0f, -1f), new PointF(0f, hh + 1f), top, bot)
            {
                WrapMode = WrapMode.TileFlipXY
            };
            gradCache[k] = lg;
            return lg;
        }

        static GraphicsPath OriginRound(float w, float h, float rad)
        {
            if (pathCache == null) pathCache = new Dictionary<PathKey, GraphicsPath>();
            var k = new PathKey
            {
                W10 = Math.Max(10, (int)Math.Round(w * 10f)),
                H10 = Math.Max(10, (int)Math.Round(h * 10f)),
                R10 = Math.Max(0, (int)Math.Round(rad * 10f))
            };
            if (pathCache.TryGetValue(k, out var p)) return p;
            if (pathCache.Count >= MaxCacheEntries)
            {
                foreach (var v in pathCache.Values) v.Dispose();
                pathCache.Clear();
            }
            p = Theme.Round(new RectangleF(0f, 0f, k.W10 / 10f, k.H10 / 10f), k.R10 / 10f);
            pathCache[k] = p;
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, Color c, float rad)
        {
            if (r.Width < 1f || r.Height < 1f || c.A == 0) return;
            var p = OriginRound(r.Width, r.Height, rad);
            var b = Brush(c);
            g.TranslateTransform(r.X, r.Y);
            g.FillPath(b, p);
            g.TranslateTransform(-r.X, -r.Y);
        }

        public static void FillVGrad(Graphics g, RectangleF r, Color top, Color bot, float rad)
        {
            if (r.Width < 1f || r.Height < 1f) return;
            if (top.ToArgb() == bot.ToArgb()) { FillRound(g, r, top, rad); return; }
            var p = OriginRound(r.Width, r.Height, rad);
            var b = VGrad((int)Math.Ceiling(r.Height), top, bot);
            g.TranslateTransform(r.X, r.Y);
            g.FillPath(b, p);
            g.TranslateTransform(-r.X, -r.Y);
        }

        public static void StrokeRound(Graphics g, RectangleF r, Color c, float rad, float width = 1f)
        {
            if (r.Width < 1f || r.Height < 1f || c.IsEmpty || c.A == 0) return;
            var p = OriginRound(r.Width, r.Height, rad);
            var pen = Pen(c, width);
            g.TranslateTransform(r.X, r.Y);
            g.DrawPath(pen, p);
            g.TranslateTransform(-r.X, -r.Y);
        }

        // Directional 1px specular top catch-light clipped cleanly to the top band of the rounded rect
        public static void DrawTopRim(Graphics g, RectangleF r, float rad, Color rimColor, float s)
        {
            if (r.Width < 4f || r.Height < 4f || rimColor.IsEmpty || rimColor.A == 0) return;
            float inset = Math.Max(0.5f, s * 0.5f);
            var inner = new RectangleF(r.X + inset, r.Y + inset, r.Width - inset * 2f, r.Height - inset * 2f);
            var oldClip = g.Clip;
            float bandH = Math.Min(r.Height * 0.45f, Math.Max(rad * 0.85f, s * 3f));
            g.SetClip(new RectangleF(r.X - 1f, r.Y - 1f, r.Width + 2f, bandH + 1f), CombineMode.Intersect);
            StrokeRound(g, inner, rimColor, Math.Max(1f, rad - inset), Math.Max(1f, s));
            g.Clip = oldClip;
        }

        // Elevated card / row materiality across Dark, OLED, and Warm Light
        public static void DrawCard(Graphics g, RectangleF r, float rad, float s, float hoverT = 0f, bool focused = false, Color? baseColor = null, Color? edgeColor = null)
        {
            if (r.Width < 2f || r.Height < 2f) return;
            hoverT = Motion.Clamp01(hoverT);

            // Soft subtle elevation shadow (Warm Light and Dark; OLED stays pure black around cards)
            if (Theme.Mode == ThemeMode.Light)
            {
                int sa = (int)Math.Round(10 + 6 * hoverT);
                FillRound(g, new RectangleF(r.X, r.Y + Math.Max(1f, s * 1.4f), r.Width, r.Height), Color.FromArgb(sa, 30, 27, 24), rad);
            }
            else if (Theme.Mode == ThemeMode.Dark && hoverT > 0.02f)
            {
                int sa = (int)Math.Round(22 * hoverT);
                FillRound(g, new RectangleF(r.X, r.Y + Math.Max(1f, s * 1.5f), r.Width, r.Height), Color.FromArgb(sa, 0, 0, 0), rad);
            }

            Color c0 = baseColor ?? Theme.Tile;
            Color cBase = hoverT > 0.001f && baseColor == null ? Theme.Mix(c0, Theme.TileHover, hoverT) : c0;
            Color top, bot, rim;

            switch (Theme.Mode)
            {
                case ThemeMode.Oled:
                    top = Theme.Mix(cBase, Color.White, 0.032f + hoverT * 0.015f);
                    bot = Theme.Mix(cBase, Color.Black, 0.14f);
                    rim = Color.FromArgb(22 + (int)(12 * hoverT), 255, 255, 255);
                    break;
                case ThemeMode.Light:
                    top = Theme.Mix(cBase, Theme.TopHighlight, 0.55f + hoverT * 0.15f);
                    bot = Theme.Mix(cBase, Theme.Bg, 0.16f);
                    rim = Color.FromArgb(210, Theme.TopHighlight);
                    break;
                default: // Dark
                    top = Theme.Mix(cBase, Color.White, 0.036f + hoverT * 0.016f);
                    bot = Theme.Mix(cBase, Color.Black, 0.035f);
                    rim = Color.FromArgb(24 + (int)(14 * hoverT), 255, 255, 255);
                    break;
            }

            FillVGrad(g, r, top, bot, rad);
            DrawTopRim(g, r, rad, rim, s);

            Color edge = focused ? Theme.FocusEdge
                : edgeColor ?? (hoverT > 0.001f ? Theme.Mix(Theme.TileEdge, Theme.TileEdgeHover, hoverT) : Theme.TileEdge);
            StrokeRound(g, r, edge, rad, Math.Max(1f, s));
        }

        // Secondary tactile button surface
        public static void DrawSecondaryButton(Graphics g, RectangleF r, float rad, float s, float hoverT, float pressT, bool disabled = false, Color? baseCol = null, Color? hoverCol = null, Color? edgeCol = null)
        {
            if (disabled)
            {
                FillRound(g, r, Theme.BtnOff, rad);
                return;
            }
            hoverT = Motion.Clamp01(hoverT);
            pressT = Motion.Clamp01(pressT);
            Color b0 = baseCol ?? Theme.Btn;
            Color b1 = hoverCol ?? Theme.BtnHover;
            Color mid = Theme.Mix(b0, b1, hoverT);
            if (pressT > 0.001f)
                mid = Theme.Mix(mid, Theme.IsLight ? Color.Black : Color.White, pressT * (Theme.IsLight ? 0.045f : -0.04f));

            Color top = Theme.IsLight ? Theme.Mix(mid, Theme.TopHighlight, 0.5f) : Theme.Mix(mid, Color.White, 0.04f);
            Color bot = Theme.Mix(mid, Color.Black, Theme.IsLight ? 0.025f : 0.05f);
            FillVGrad(g, r, top, bot, rad);

            Color rim = Theme.IsLight ? Color.FromArgb(180, Theme.TopHighlight) : Color.FromArgb(20 + (int)(10 * hoverT), 255, 255, 255);
            DrawTopRim(g, r, rad, rim, s);

            Color stroke = edgeCol ?? (Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.BtnEdge);
            if (!stroke.IsEmpty) StrokeRound(g, r, stroke, rad, Math.Max(1f, s));
        }

        // Luminous Accent Fill: vertical brightness shift + 1px top catch-light (ONLY for primary buttons, active pills, checked toggles — NEVER sliders)
        public static void DrawAccentFill(Graphics g, RectangleF r, float rad, float s, float hoverT = 0f, float pressT = 0f)
        {
            if (r.Width < 1f || r.Height < 1f) return;
            hoverT = Motion.Clamp01(hoverT);
            pressT = Motion.Clamp01(pressT);

            Color acc = Theme.Mix(Theme.Accent, Color.White, hoverT * 0.16f);
            if (pressT > 0.001f) acc = Theme.Mix(acc, Color.Black, pressT * 0.09f);

            Color top = Theme.Mix(acc, Color.White, 0.13f);
            Color bot = Theme.Mix(acc, Color.Black, 0.09f);

            if (Theme.Mode == ThemeMode.Light)
                FillRound(g, new RectangleF(r.X, r.Y + Math.Max(1f, s), r.Width, r.Height), Color.FromArgb(18, 30, 27, 24), rad);

            FillVGrad(g, r, top, bot, rad);
            DrawTopRim(g, r, rad, Color.FromArgb(Theme.IsLight ? 110 : 82, 255, 255, 255), s);

            if (Theme.IsLight)
                StrokeRound(g, r, Color.FromArgb(32, 0, 0, 0), rad, Math.Max(1f, s));
        }

        // Apple/iOS-style spring-sliding toggle switch (brief horizontal thumb stretch mid-flight + track crossfade + soft shadow)
        public static void DrawSwitch(Graphics g, RectangleF pill, float pos01, float hover01, float press01, bool enabled, bool focused, float s)
        {
            pos01 = Motion.Clamp01(pos01);
            hover01 = Motion.Clamp01(hover01);
            press01 = Motion.Clamp01(press01);
            float rad = pill.Height / 2f;

            if (!enabled)
            {
                if (pos01 > 0.5f) FillRound(g, pill, Theme.Dim, rad);
                else StrokeRound(g, pill, Theme.Dim, rad, Math.Max(1f, s));
            }
            else
            {
                // Off track base + hover tint
                Color offBg = Theme.Mix(Theme.CardSoft, Theme.Hover, hover01);
                FillRound(g, pill, offBg, rad);
                Color offEdge = focused ? Theme.Text : Theme.Mix(Theme.Sub, Theme.Text, hover01 * 0.5f);
                if (pos01 < 0.99f)
                    StrokeRound(g, pill, Color.FromArgb((int)(255 * (1f - pos01)), offEdge), rad, Math.Max(1f, s));

                // Crossfade luminous accent track
                if (pos01 > 0.01f)
                {
                    if (pos01 >= 0.99f)
                    {
                        DrawAccentFill(g, pill, rad, s, hover01, press01);
                    }
                    else
                    {
                        Color acc = Color.FromArgb((int)(255 * pos01), Theme.Mix(Theme.Accent, Color.White, hover01 * 0.14f));
                        FillRound(g, pill, acc, rad);
                    }
                }
            }

            // Thumb size + mid-flight / press horizontal stretch
            float dOff = pill.Height * 0.60f;
            float dOn = pill.Height * 0.70f;
            float th = dOff + (dOn - dOff) * pos01;
            float midFlight = 4f * pos01 * (1f - pos01); // peaks at 1.0 mid-glide
            float stretchPx = enabled ? (Math.Max(press01 * 0.24f, midFlight * 0.30f) * th) : 0f;
            float tw = th + stretchPx;

            float pad = (pill.Height - th) / 2f;
            float leftX = pill.X + pad + s * 0.5f;
            float rightX = pill.Right - pad - s * 0.5f - tw;
            float kx = leftX + (rightX - leftX) * pos01;
            float ky = pill.Y + (pill.Height - th) / 2f;
            var thumb = new RectangleF(kx, ky, tw, th);

            // Soft thumb shadow
            if (enabled)
                FillRound(g, new RectangleF(thumb.X, thumb.Y + Math.Max(0.8f, s), thumb.Width, thumb.Height), Color.FromArgb(44, 0, 0, 0), th / 2f);

            Color offThumb = !enabled ? Theme.Dim : (Theme.IsLight ? Theme.TopHighlight : Theme.Mix(Theme.Sub, Theme.Text, hover01 * 0.5f));
            Color onThumb = !enabled ? Theme.CardSoft : Theme.OnAccent;
            Color thumbCol = Theme.Mix(offThumb, onThumb, pos01);
            FillRound(g, thumb, thumbCol, th / 2f);
            if (Theme.IsLight && pos01 < 0.5f && enabled)
                StrokeRound(g, thumb, Color.FromArgb((int)(140 * (1f - pos01 * 2f)), Theme.Border), th / 2f, Math.Max(1f, s));
        }

        // Razor-sharp solid Theme.Accent slider (NO gradient, NO fuzzy glow): spring hover-inflation, crisp blooming knob, live drag pill
        public static void DrawSlider(Graphics g, Rectangle baseTrack, int pct, float inflate01, float drag01, Font pctFont, Rectangle pctBounds, float s)
        {
            pct = Math.Max(0, Math.Min(100, pct));
            inflate01 = Motion.Clamp01(inflate01);
            drag01 = Motion.Clamp01(drag01);

            float idleH = Math.Max(2f, baseTrack.Height);
            float hotH = idleH + s * 2.5f; // ~4px -> ~6.5px hovered/dragging
            float th = idleH + (hotH - idleH) * inflate01;
            float cy = baseTrack.Y + baseTrack.Height / 2f;
            var tr = new RectangleF(baseTrack.X, cy - th / 2f, baseTrack.Width, th);

            Color trackCol = inflate01 > 0.01f ? Theme.Mix(Theme.Track, Theme.Text, inflate01 * 0.10f) : Theme.Track;
            FillRound(g, tr, trackCol, th / 2f);

            float fx = tr.X + tr.Width * (pct / 100f);
            float fw = Math.Max(th, fx - tr.X);
            FillRound(g, new RectangleF(tr.X, tr.Y, Math.Min(tr.Width, fw), th), Theme.Accent, th / 2f);

            // Crisp blooming knob
            float outerR = s * (8.2f + 1.4f * inflate01);
            float innerR = s * (4.6f + 1.4f * inflate01);
            var kc = new PointF(fx, cy);

            if (Theme.IsLight)
                g.FillEllipse(Brush(Color.FromArgb(26, 30, 27, 24)), kc.X - outerR, kc.Y - outerR + s, outerR * 2f, outerR * 2f);

            g.FillEllipse(Brush(Theme.Knob), kc.X - outerR, kc.Y - outerR, outerR * 2f, outerR * 2f);
            Color kEdge = Theme.Hairline != Color.Empty ? Theme.Hairline : Color.FromArgb(70, 0, 0, 0);
            g.DrawEllipse(Pen(kEdge, Math.Max(1f, s)), kc.X - outerR, kc.Y - outerR, outerR * 2f, outerR * 2f);
            g.FillEllipse(Brush(Theme.Accent), kc.X - innerR, kc.Y - innerR, innerR * 2f, innerR * 2f);

            // Percentage readout + live highlighted pill while dragging
            if (pctFont != null && pctBounds.Width > 0)
            {
                if (drag01 > 0.02f)
                {
                    var pillR = new RectangleF(pctBounds.X + s * 2f, pctBounds.Y + s * 2f, pctBounds.Width - s * 2f, pctBounds.Height - s * 4f);
                    FillRound(g, pillR, Color.FromArgb((int)(38 * drag01), Theme.Accent), pillR.Height / 2f);
                    StrokeRound(g, pillR, Color.FromArgb((int)(95 * drag01), Theme.AccentText), pillR.Height / 2f, Math.Max(1f, s));
                    System.Windows.Forms.TextRenderer.DrawText(g, pct + "%", pctFont, System.Drawing.Rectangle.Round(pillR),
                        drag01 > 0.5f ? Theme.AccentText : Theme.Text, Ux.C);
                }
                else
                {
                    System.Windows.Forms.TextRenderer.DrawText(g, pct + "%", pctFont, pctBounds, Theme.Text, Ux.R);
                }
            }
        }
    }
}
