using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace SofTerPro.UI
{
    /// <summary>
    /// Draws text as a 5x7 LED dot matrix. Lit dots use <see cref="Foreground"/>; every other dot
    /// of the grid is drawn with <see cref="UnlitBrush"/> so the text looks like an LED panel.
    /// Used for the brand, page titles and the export readout. Body text stays in a normal font.
    /// </summary>
    public class DotMatrixText : FrameworkElement
    {
        private const int Cols = 5, Rows = 7, Gap = 1;

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(DotMatrixText),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty PitchProperty = DependencyProperty.Register(
            nameof(Pitch), typeof(double), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty DotSizeProperty = DependencyProperty.Register(
            nameof(DotSize), typeof(double), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(2.8, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
            nameof(Foreground), typeof(Brush), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty UnlitBrushProperty = DependencyProperty.Register(
            nameof(UnlitBrush), typeof(Brush), typeof(DotMatrixText),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
        /// <summary>Distance between dot centres.</summary>
        public double Pitch { get => (double)GetValue(PitchProperty); set => SetValue(PitchProperty, value); }
        public double DotSize { get => (double)GetValue(DotSizeProperty); set => SetValue(DotSizeProperty, value); }
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
        public Brush UnlitBrush { get => (Brush)GetValue(UnlitBrushProperty); set => SetValue(UnlitBrushProperty, value); }

        private static string Normalize(string text) => (text ?? "").ToUpperInvariant();

        protected override Size MeasureOverride(Size availableSize)
        {
            int n = Normalize(Text).Length;
            if (n == 0) return new Size(0, Rows * Pitch);
            return new Size((n * (Cols + Gap) - Gap) * Pitch, Rows * Pitch);
        }

        protected override void OnRender(DrawingContext dc)
        {
            string text = Normalize(Text);
            if (text.Length == 0) return;

            double pitch = Pitch, r = Math.Max(0.3, DotSize / 2);
            var lit = new GeometryGroup();
            var unlit = new GeometryGroup();

            for (int i = 0; i < text.Length; i++)
            {
                string[] glyph;
                if (!Font.TryGetValue(text[i], out glyph)) glyph = Font['?'];
                double x0 = i * (Cols + Gap) * pitch;
                for (int row = 0; row < Rows; row++)
                {
                    for (int col = 0; col < Cols; col++)
                    {
                        var c = new Point(x0 + col * pitch + pitch / 2, row * pitch + pitch / 2);
                        var dot = new EllipseGeometry(c, r, r);
                        if (glyph[row][col] == '1') lit.Children.Add(dot); else if (text[i] != ' ') unlit.Children.Add(dot);
                    }
                }
            }

            if (UnlitBrush != null && unlit.Children.Count > 0) dc.DrawGeometry(UnlitBrush, null, unlit);
            dc.DrawGeometry(Foreground, null, lit);
        }

        // ------------------------------------------------------------------ 5x7 font
        private static readonly Dictionary<char, string[]> Font = Build();

        private static Dictionary<char, string[]> Build()
        {
            var f = new Dictionary<char, string[]>();
            void G(char ch, string rows) { f[ch] = rows.Split(','); }

            G(' ', "00000,00000,00000,00000,00000,00000,00000");
            G('A', "01110,10001,10001,11111,10001,10001,10001");
            G('B', "11110,10001,10001,11110,10001,10001,11110");
            G('C', "01110,10001,10000,10000,10000,10001,01110");
            G('D', "11110,10001,10001,10001,10001,10001,11110");
            G('E', "11111,10000,10000,11110,10000,10000,11111");
            G('F', "11111,10000,10000,11110,10000,10000,10000");
            G('G', "01110,10001,10000,10111,10001,10001,01111");
            G('H', "10001,10001,10001,11111,10001,10001,10001");
            G('I', "01110,00100,00100,00100,00100,00100,01110");
            G('J', "00111,00010,00010,00010,00010,10010,01100");
            G('K', "10001,10010,10100,11000,10100,10010,10001");
            G('L', "10000,10000,10000,10000,10000,10000,11111");
            G('M', "10001,11011,10101,10101,10001,10001,10001");
            G('N', "10001,11001,10101,10011,10001,10001,10001");
            G('O', "01110,10001,10001,10001,10001,10001,01110");
            G('P', "11110,10001,10001,11110,10000,10000,10000");
            G('Q', "01110,10001,10001,10001,10101,10010,01101");
            G('R', "11110,10001,10001,11110,10100,10010,10001");
            G('S', "01111,10000,10000,01110,00001,00001,11110");
            G('T', "11111,00100,00100,00100,00100,00100,00100");
            G('U', "10001,10001,10001,10001,10001,10001,01110");
            G('V', "10001,10001,10001,10001,10001,01010,00100");
            G('W', "10001,10001,10001,10101,10101,11011,10001");
            G('X', "10001,10001,01010,00100,01010,10001,10001");
            G('Y', "10001,10001,01010,00100,00100,00100,00100");
            G('Z', "11111,00001,00010,00100,01000,10000,11111");
            G('0', "01110,10001,10011,10101,11001,10001,01110");
            G('1', "00100,01100,00100,00100,00100,00100,01110");
            G('2', "01110,10001,00001,00010,00100,01000,11111");
            G('3', "11110,00001,00001,01110,00001,00001,11110");
            G('4', "00010,00110,01010,10010,11111,00010,00010");
            G('5', "11111,10000,11110,00001,00001,10001,01110");
            G('6', "00110,01000,10000,11110,10001,10001,01110");
            G('7', "11111,00001,00010,00100,01000,01000,01000");
            G('8', "01110,10001,10001,01110,10001,10001,01110");
            G('9', "01110,10001,10001,01111,00001,00010,01100");
            G('-', "00000,00000,00000,11111,00000,00000,00000");
            G('.', "00000,00000,00000,00000,00000,01100,01100");
            G(',', "00000,00000,00000,00000,01100,00100,01000");
            G(':', "00000,01100,01100,00000,01100,01100,00000");
            G('/', "00001,00001,00010,00100,01000,10000,10000");
            G('&', "01100,10010,10100,01000,10101,10010,01101");
            G('+', "00000,00100,00100,11111,00100,00100,00000");
            G('(', "00010,00100,01000,01000,01000,00100,00010");
            G(')', "01000,00100,00010,00010,00010,00100,01000");
            G('!', "00100,00100,00100,00100,00100,00000,00100");
            G('?', "01110,10001,00001,00010,00100,00000,00100");
            G('_', "00000,00000,00000,00000,00000,00000,11111");
            G('%', "11001,11010,00010,00100,01000,01011,10011");
            G('#', "01010,01010,11111,01010,11111,01010,01010");
            G('·', "00000,00000,00000,01100,01100,00000,00000");
            G('\'', "00100,00100,01000,00000,00000,00000,00000");
            return f;
        }
    }
}
