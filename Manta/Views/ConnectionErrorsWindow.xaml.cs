using System.Windows;
using Manta.Services;

namespace Manta.Views;

public partial class ConnectionErrorsWindow : Window
{
    public ConnectionErrorsWindow()
    {
        InitializeComponent();
        Reload();
    }

    private void Reload() => ErrorsGrid.ItemsSource = ConnectionErrorLog.All().ToList();

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Очистить журнал ошибок?", "Manta",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        ConnectionErrorLog.Clear();
        Reload();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
