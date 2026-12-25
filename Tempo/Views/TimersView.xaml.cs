using System.Windows;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace Tempo.Views
{
    public partial class TimersView : UserControl
    {
        public TimersView()
        {
            InitializeComponent();
            DataContextChanged += (s, e) =>
            {
                if (e.NewValue is TimersViewModel vm)
                {
                    vm.Confirm = (title, msg) => ConfirmDialog.Ask(Window.GetWindow(this), title, msg, "Delete");
                    // a new timer or counter opens with its name selected, ready to type
                    vm.Created += () => Dispatcher.BeginInvoke(new System.Action(() => { NameBox.Focus(); NameBox.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
                }
            };
        }

        // Big length boxes: click selects the whole number so typing replaces it.
        private void Num_Focus(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();
        private void Num_Mouse(object sender, MouseButtonEventArgs e)
        {
            var tb = (TextBox)sender;
            if (!tb.IsKeyboardFocusWithin) { e.Handled = true; tb.Focus(); }
        }
        private void Num_Leave(object sender, KeyboardFocusChangedEventArgs e)
        {
            var tb = (TextBox)sender;
            if (string.IsNullOrWhiteSpace(tb.Text)) tb.Text = "0";
        }
        private void Num_Text(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsDigit);
        private void Num_Key(object sender, KeyEventArgs e)
        {
            var tb = (TextBox)sender;
            if (e.Key == Key.Enter)
            {
                if (string.IsNullOrWhiteSpace(tb.Text)) tb.Text = "0";
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                tb.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        private void Name_Key(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter || e.Key == Key.Escape) { Keyboard.ClearFocus(); e.Handled = true; }
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is TimersViewModel vm) vm.IsNewMenuOpen = true;
        }
    }
}
