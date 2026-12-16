using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SofTerPro.UI
{
    /// <summary>Small themed "enter a name" dialog.</summary>
    public static class NameDialog
    {
        public static string Ask(Window owner, string title, string prompt, string initial)
        {
            var win = new Window
            {
                Title = title,
                Owner = owner,
                Width = 400,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                FontFamily = owner?.FontFamily ?? new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 13,
                Foreground = System.Windows.Media.Brushes.White
            };
            try
            {
                win.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/SofTerPro;component/UI/Theme.xaml", UriKind.Absolute)
                });
                win.Background = (System.Windows.Media.Brush)win.FindResource("ContentBrush");
                win.Foreground = (System.Windows.Media.Brush)win.FindResource("TextBrush");
            }
            catch
            {
                // theme is cosmetic
            }

            var box = new TextBox { Text = initial ?? "", Margin = new Thickness(0, 8, 0, 18) };
            var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
            try { ok.Style = (Style)win.FindResource("AccentButton"); } catch { }

            ok.Click += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(box.Text)) { box.Focus(); return; }
                win.DialogResult = true;
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var panel = new StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(box);
            panel.Children.Add(buttons);
            win.Content = panel;

            DarkTitleBar.Apply(win);
            win.Loaded += (s, e) => { box.Focus(); box.SelectAll(); Keyboard.Focus(box); };
            return win.ShowDialog() == true ? box.Text.Trim() : null;
        }
    }
}
