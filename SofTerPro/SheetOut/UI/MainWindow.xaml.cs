using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SofTerPro.Models;

namespace SofTerPro.UI
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;
        private TextBox _lastTemplateBox;

        /// <summary>Designer / preview only.</summary>
        public MainWindow()
        {
            InitializeComponent();
            DarkTitleBar.Apply(this);
            Icon = IconFactory.Create(64);
            LogoImage.Source = IconFactory.Create(80);
        }

        public MainWindow(MainViewModel vm)
        {
            InitializeComponent();
            _vm = vm;
            _vm.Owner = this;
            DataContext = vm;

            DarkTitleBar.Apply(this);
            Icon = IconFactory.Create(64);
            LogoImage.Source = IconFactory.Create(80);
            _lastTemplateBox = SheetTemplateBox;

            // Keep the file being exported in view in the progress queue.
            _vm.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.CurrentJob) && _vm.CurrentJob != null)
                    QueueList.ScrollIntoView(_vm.CurrentJob);
            };
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_vm == null) { base.OnClosing(e); return; }
            if (_vm.IsBusy)
            {
                e.Cancel = true; // let the current export finish or be cancelled first
                return;
            }
            if (_vm.PendingRevisionChanges > 0)
            {
                var r = MessageBox.Show(this,
                    "You have " + _vm.PendingRevisionChanges + " revision change(s) that were not applied. Close and discard them?",
                    "SofTer-Pro", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
            }
            _vm.SaveSettings();
            base.OnClosing(e);
        }

        // ---------------------------------------------------------------- sheets

        private void CheckHighlighted_Click(object sender, RoutedEventArgs e) =>
            _vm.SetChecked(SheetGrid.SelectedItems.OfType<SheetItem>(), true);

        private void UncheckHighlighted_Click(object sender, RoutedEventArgs e) =>
            _vm.SetChecked(SheetGrid.SelectedItems.OfType<SheetItem>(), false);

        // ---------------------------------------------------------------- naming

        private void Template_GotFocus(object sender, KeyboardFocusChangedEventArgs e) =>
            _lastTemplateBox = (TextBox)sender;

        private void InsertText(string text)
        {
            TextBox box = _lastTemplateBox ?? SheetTemplateBox;
            int caret = box.CaretIndex;
            if (box.SelectionLength > 0)
            {
                caret = box.SelectionStart;
                box.Text = box.Text.Remove(box.SelectionStart, box.SelectionLength);
            }
            box.Text = (box.Text ?? "").Insert(caret, text);
            box.Focus();
            box.CaretIndex = caret + text.Length;
        }

        private void InsertText_Click(object sender, RoutedEventArgs e) =>
            InsertText((string)((FrameworkElement)sender).Tag ?? "");

        private void ClearTemplate_Click(object sender, RoutedEventArgs e)
        {
            SheetTemplateBox.Text = "";
            SheetTemplateBox.Focus();
        }

        private void InsertSelectedToken()
        {
            var token = TokenList.SelectedItem as ParameterToken;
            if (token != null) InsertText(token.Token);
        }

        private void InsertToken_Click(object sender, RoutedEventArgs e) => InsertSelectedToken();

        private void TokenList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => InsertSelectedToken();

        private void SheetPreset_Click(object sender, RoutedEventArgs e)
        {
            var preset = ((FrameworkElement)sender).DataContext as NamingPreset;
            if (preset != null) _vm.Settings.SheetTemplate = preset.Template;
        }

        private void ModelPreset_Click(object sender, RoutedEventArgs e)
        {
            var preset = ((FrameworkElement)sender).DataContext as NamingPreset;
            if (preset != null) _vm.Settings.ModelTemplate = preset.Template;
        }
    }
}
