using System.Windows;
using System.Windows.Controls;
using Manta.Models;
using Manta.Services;

namespace Manta.Views;

public partial class ProfileEditWindow : Window
{
    private bool _ready;

    public ConnectionProfile Profile { get; private set; }
    public string? Password { get; private set; }
    public string? Passphrase { get; private set; }
    public bool ClearPassword { get; private set; }
    public bool ClearPassphrase { get; private set; }

    public ProfileEditWindow(ConnectionProfile? existing = null)
    {
        InitializeComponent();
        Profile = existing?.Clone() ?? new ConnectionProfile();
        _ready = true;
        LoadFromProfile();
        AppLog.Info($"ProfileEditWindow opened (edit={existing is not null})");
    }

    private void LoadFromProfile()
    {
        NameBox.Text = Profile.Name;
        CategoryBox.Text = Profile.Category ?? string.Empty;
        HostBox.Text = Profile.Host;
        PortBox.Text = Profile.Port > 0 ? Profile.Port.ToString() : (Profile.Kind == ConnectionKind.Rdp ? "3389" : "22");
        UserBox.Text = Profile.Username;
        KeyPathBox.Text = Profile.PrivateKeyPath ?? string.Empty;

        KindBox.SelectedIndex = Profile.Kind == ConnectionKind.Rdp ? 1 : 0;
        AuthBox.SelectedIndex = Profile.Auth == AuthKind.PrivateKey ? 1 : 0;

        SecretHint.Text = Profile.HasPasswordSecret || Profile.HasPassphraseSecret
            ? "Секреты уже сохранены через DPAPI. Пустое поле пароля/passphrase не затирает их."
            : "Пароли шифруются DPAPI (CurrentUser) и не пишутся в profiles.json.";

        UpdateVisibility();
    }

    private void KindBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdateVisibility();
    }

    private void AuthBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        // SelectionChanged может сработать во время InitializeComponent — до готовности полей.
        if (!_ready || KindBox is null || AuthBox is null || SshAuthPanel is null || PortBox is null)
            return;
        if (KeyPathLabel is null || KeyPathPanel is null || PassphraseLabel is null ||
            PassphraseBox is null || ClearPassphraseBox is null)
            return;

        var isRdp = KindBox.SelectedIndex == 1;
        SshAuthPanel.Visibility = isRdp ? Visibility.Collapsed : Visibility.Visible;

        if (isRdp)
        {
            if (string.IsNullOrWhiteSpace(PortBox.Text) || PortBox.Text == "22")
                PortBox.Text = "3389";
            return;
        }

        if (PortBox.Text == "3389")
            PortBox.Text = "22";

        var keyAuth = AuthBox.SelectedIndex == 1;
        var keyVis = keyAuth ? Visibility.Visible : Visibility.Collapsed;
        KeyPathLabel.Visibility = keyVis;
        KeyPathPanel.Visibility = keyVis;
        PassphraseLabel.Visibility = keyVis;
        PassphraseBox.Visibility = keyVis;
        ClearPassphraseBox.Visibility = keyVis;
    }

    private void BrowseKey_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Приватный ключ SSH",
            Filter = "Ключи|*.*;id_rsa;id_ed25519;*.pem|Все файлы|*.*"
        };
        if (dlg.ShowDialog(this) == true)
            KeyPathBox.Text = dlg.FileName;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(HostBox.Text) || string.IsNullOrWhiteSpace(UserBox.Text))
        {
            MessageBox.Show(this, "Укажите хост и пользователя.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            MessageBox.Show(this, "Некорректный порт.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var isRdp = KindBox.SelectedIndex == 1;
        Profile.Name = NameBox.Text.Trim();
        Profile.Category = string.IsNullOrWhiteSpace(CategoryBox.Text) ? null : CategoryBox.Text.Trim();
        Profile.Kind = isRdp ? ConnectionKind.Rdp : ConnectionKind.Ssh;
        Profile.Host = HostBox.Text.Trim();
        Profile.Port = port;
        Profile.Username = UserBox.Text.Trim();
        Profile.Auth = isRdp || AuthBox.SelectedIndex == 0 ? AuthKind.Password : AuthKind.PrivateKey;
        Profile.PrivateKeyPath = Profile.Auth == AuthKind.PrivateKey
            ? (string.IsNullOrWhiteSpace(KeyPathBox.Text) ? null : KeyPathBox.Text.Trim())
            : null;

        if (Profile.Auth == AuthKind.PrivateKey && string.IsNullOrWhiteSpace(Profile.PrivateKeyPath))
        {
            MessageBox.Show(this, "Укажите путь к приватному ключу.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password;
        Passphrase = string.IsNullOrEmpty(PassphraseBox.Password) ? null : PassphraseBox.Password;
        ClearPassword = ClearPasswordBox.IsChecked == true;
        ClearPassphrase = ClearPassphraseBox.IsChecked == true;

        DialogResult = true;
        Close();
    }
}
