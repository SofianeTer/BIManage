using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SofTerPro.UI
{
    /// <summary>Draws the SofTer-Pro icon in code, so the add-in ships as a single DLL.
    /// A dark tile with a scarlet dot-matrix "export" arrow leaving a sheet.</summary>
    public static class IconFactory
    {
        // 7x7 dot pattern: sheet column on the left, arrow pointing out to the right.
        private static readonly string[] Pattern =
        {
            "0010000",
            "0010100",
            "1111110",
            "1111111",
            "1111110",
            "0010100",
            "0010000",
        };

        public static BitmapSource Create(int size)
        {
            double s = size;
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                var bg = new LinearGradientBrush(Color.FromRgb(0x2A, 0x10, 0x16), Color.FromRgb(0x0E, 0x05, 0x07), 90);
                dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(Color.FromRgb(0x6B, 0x22, 0x30)), Math.Max(1, s / 32)),
                                        new Rect(0.5, 0.5, s - 1, s - 1), s * 0.2, s * 0.2);

                int n = Pattern.Length;
                double margin = s * 0.17, pitch = (s - 2 * margin) / n, r = pitch * (size >= 24 ? 0.36 : 0.42);
                var lit = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x70));
                var dim = new SolidColorBrush(Color.FromArgb(0x55, 0xD4, 0x2A, 0x40));
                for (int row = 0; row < n; row++)
                {
                    for (int col = 0; col < n; col++)
                    {
                        var c = new Point(margin + col * pitch + pitch / 2, margin + row * pitch + pitch / 2);
                        if (Pattern[row][col] == '1') dc.DrawEllipse(lit, null, c, r, r);
                        else if (size >= 24) dc.DrawEllipse(dim, null, c, r * 0.55, r * 0.55);
                    }
                }
            }

            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            bmp.Freeze();
            return bmp;
        }
    }
}
