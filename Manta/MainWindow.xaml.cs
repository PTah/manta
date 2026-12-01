using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Models;
using Manta.Services;
using Manta.Views;

namespace Manta;

public partial class MainWindow : Window
{
    private readonly CredentialStore _secrets = new();
    private readonly ProfileRepository _profiles;

    public MainWindow()
    {
        InitializeComponent();
        _profiles = new ProfileRepository(_secrets);
        DataPathHint.Text = $"Данные: {AppPaths.Root}";
        DataPathHint.Visibility = Visibility.Visible;
        RefreshProfiles();
    }

    private void RefreshProfiles()
    {
        ProfilesList.ItemsSource = null;
        ProfilesList.ItemsSource = _profiles.All;
        StatusText.Text = $"Профилей: {_profiles.All.Count} · {AppPaths.Root}";
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e) => EditAndSave(null);

    private void EditProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesList.SelectedItem is ConnectionProfile selected)
            EditAndSave(selected);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesList.SelectedItem is not ConnectionProfile selected)
            return;

        var confirm = MessageBox.Show(
            this,
            $"Удалить профиль «{selected.DisplayTitle}» и его секреты?",
            "Manta",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        _profiles.Delete(selected.Id);
        RefreshProfiles();
    }

    private void OpenProfile_Click(object sender, RoutedEventArgs e) => OpenSelectedProfile();

    private void ProfilesList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedProfile();

    private void OpenSelectedProfile()
    {
        if (ProfilesList.SelectedItem is not ConnectionProfile selected)
            return;

        // Подключение сессий — этапы 2/4. Пока показываем карточку профиля.
        var secretHint = selected.HasPasswordSecret ? "пароль есть" : "пароля нет";
        var tab = new TabItem
        {
            Header = $"{selected.KindLabel}: {selected.DisplayTitle}",
            Content = new TextBlock
            {
                Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.LightGray,
                Text = $"{selected.KindLabel} {selected.Username}@{selected.Host}:{selected.Port}\n" +
                       $"Auth: {selected.Auth}\nСекрет: {secretHint}\n\n" +
                       "Открытие живой сессии будет на этапах 2 (SSH) и 4 (RDP)."
            }
        };
        SessionsTabs.Items.Add(tab);
        SessionsTabs.SelectedItem = tab;
    }

    private void EditAndSave(ConnectionProfile? existing)
    {
        var dlg = new ProfileEditWindow(existing) { Owner = this };
        if (dlg.ShowDialog() != true)
            return;

        try
        {
            _profiles.Upsert(dlg.Profile, dlg.Password, dlg.Passphrase, dlg.ClearPassword, dlg.ClearPassphrase);
            RefreshProfiles();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
