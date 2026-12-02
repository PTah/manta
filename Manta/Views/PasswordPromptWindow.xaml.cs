using System.Windows;

namespace Manta.Views;

public partial class PasswordPromptWindow : Window
{
    public string? Password { get; private set; }
    public bool SavePassword { get; private set; }

    public PasswordPromptWindow(string userAtHost)
    {
        InitializeComponent();
        HintText.Text = $"Для подключения к {userAtHost} нужен пароль.\nВ профиле сохранённый пароль не найден.";
        Loaded += (_, _) => PasswordBox.Focus();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(PasswordBox.Password))
        {
            MessageBox.Show(this, "Введите пароль.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Password = PasswordBox.Password;
        SavePassword = SaveBox.IsChecked == true;
        DialogResult = true;
        Close();
    }
}
