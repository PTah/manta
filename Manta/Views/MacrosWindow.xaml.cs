using System.Windows;
using System.Windows.Input;
using Manta.Services;

namespace Manta.Views;

public partial class MacrosWindow : Window
{
    private readonly MacroStore _macros;
    public MacroEntry? Selected { get; private set; }
    public bool RunRequested { get; private set; }

    public MacrosWindow(MacroStore macros)
    {
        InitializeComponent();
        _macros = macros;
        Reload();
    }

    private void Reload() => MacroList.ItemsSource = _macros.All.OrderBy(m => m.Name).ToList();

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        if (MacroList.SelectedItem is not MacroEntry m)
            return;
        Selected = m;
        RunRequested = true;
        DialogResult = true;
        Close();
    }

    private void MacroList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e) => Run_Click(sender, e);

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (MacroList.SelectedItem is not MacroEntry m)
            return;
        if (MessageBox.Show(this, $"Удалить макрос «{m.Name}»?", "Manta",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _macros.Delete(m.Id);
        Reload();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
