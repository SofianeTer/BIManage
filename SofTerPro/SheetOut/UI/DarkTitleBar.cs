using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SofTerPro.UI
{
    /// <summary>Makes the native title bar match the dark scarlet theme (Windows 10 20H1+ / Windows 11). Cosmetic: failures are ignored.</summary>
    public static class DarkTitleBar
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private const int UseImmersiveDarkMode = 20;
        private const int CaptionColor = 35;
        private const int TextColor = 36;

        public static void Apply(Window window)
        {
            window.SourceInitialized += (s, e) =>
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(window).Handle;
                    int on = 1;
                    DwmSetWindowAttribute(hwnd, UseImmersiveDarkMode, ref on, sizeof(int));
                    int caption = 0x07050B;   // #0B0507 as COLORREF (BGR)
                    int text = 0xEBE9F4;      // #F4E9EB
                    DwmSetWindowAttribute(hwnd, CaptionColor, ref caption, sizeof(int));
                    DwmSetWindowAttribute(hwnd, TextColor, ref text, sizeof(int));
                }
                catch
                {
                    // older Windows: keep the default title bar
                }
            };
        }
    }
}
