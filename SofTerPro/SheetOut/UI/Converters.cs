using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SofTerPro.Models;

namespace SofTerPro.UI
{
    /// <summary>true -> Visible. ConverterParameter "invert" flips it. Numbers: non-zero -> Visible.</summary>
    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool b;
            if (value is bool) b = (bool)value;
            else if (value is int) b = (int)value != 0;
            else if (value is string) b = !string.IsNullOrEmpty((string)value);
            else b = value != null;

            if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase)) b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is Visibility && (Visibility)value == Visibility.Visible;
        }
    }

    /// <summary>Two-way: an int equals the ConverterParameter. Lets sidebar RadioButtons drive the page index.</summary>
    public class IntEqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int target;
            return value is int && int.TryParse(parameter as string, out target) && (int)value == target;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int target;
            if (value is bool && (bool)value && int.TryParse(parameter as string, out target)) return target;
            return Binding.DoNothing;
        }
    }

    /// <summary>Two-way boolean NOT (for the second RadioButton of an on/off pair).</summary>
    public class InvertBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool && (bool)value);
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool && (bool)value);
    }

    public class LogLevelToBrushConverter : IValueConverter
    {
        // Readable on the dark scarlet surfaces; errors use orange so they stay distinct from the scarlet accent.
        private static readonly Brush Info = Freeze(new SolidColorBrush(Color.FromRgb(0xB7, 0x9D, 0xA4)));
        private static readonly Brush Ok = Freeze(new SolidColorBrush(Color.FromRgb(0x53, 0xC4, 0x8D)));
        private static readonly Brush Warn = Freeze(new SolidColorBrush(Color.FromRgb(0xED, 0xB0, 0x4A)));
        private static readonly Brush Err = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x4C)));

        private static Brush Freeze(Brush b) { b.Freeze(); return b; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            switch (value is LogLevel ? (LogLevel)value : LogLevel.Info)
            {
                case LogLevel.Success: return Ok;
                case LogLevel.Warning: return Warn;
                case LogLevel.Error: return Err;
                default: return Info;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
