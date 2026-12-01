using System.Windows;
using Manta.Models;

namespace Manta.Views;

public partial class VaultEntryWindow : Window
{
    public VaultCredential Entry { get; private set; }
    public string? Password { get; private set; }
    public bool ClearPassword { get; private set; }

    public VaultEntryWindow(VaultCredential? existing = null)
    {
        InitializeComponent();
        Entry = existing?.Clone() ?? new VaultCredential();
        TitleBox.Text = Entry.Title;
        UserBox.Text = Entry.Username;
        if (Entry.HasPassword)
            PasswordLabel.Text = "Пароль (оставьте пустым, чтобы не менять)";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(UserBox.Text))
        {
            MessageBox.Show(this, "Укажите логин.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Entry.Title = TitleBox.Text.Trim();
        Entry.Username = UserBox.Text.Trim();
        Password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password;
        ClearPassword = ClearPasswordBox.IsChecked == true;
        DialogResult = true;
        Close();
    }
}
