using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Models;
using Manta.Services;
using Manta.Services.Ssh;

namespace Manta.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly VaultStore _vault;
    private readonly ProfileRepository _profiles;
    private readonly KnownHostsStore _knownHosts;
    private readonly Action? _onProfilesChanged;

    public SettingsWindow(
        AppSettings settings,
        VaultStore vault,
        ProfileRepository profiles,
        KnownHostsStore knownHosts,
        Action? onProfilesChanged = null)
    {
        InitializeComponent();
        _settings = settings;
        _vault = vault;
        _profiles = profiles;
        _knownHosts = knownHosts;
        _onProfilesChanged = onProfilesChanged;

        ThemeBox.SelectedIndex = string.Equals(_settings.Theme, ThemeService.Light, StringComparison.OrdinalIgnoreCase)
            ? 1
            : 0;

        SshDirBox.Text = string.IsNullOrWhiteSpace(_settings.SshDirectory)
            ? SshDotSshReader.DefaultDirectory
            : _settings.SshDirectory;

        RefreshVault();
    }

    private void RefreshVault()
    {
        _vault.Reload();
        VaultList.ItemsSource = null;
        VaultList.ItemsSource = _vault.All.ToList();
    }

    private void ThemeBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeBox.SelectedItem is not ComboBoxItem { Tag: string tag })
            return;

        _settings.Theme = tag;
        _settings.Save();
        ThemeService.Apply(tag);
    }

    private void BrowseSshDir_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Каталог OpenSSH (.ssh)",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(SshDirBox.Text) ? SshDirBox.Text : SshDotSshReader.DefaultDirectory
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            SshDirBox.Text = dlg.SelectedPath;
    }

    private void ImportSsh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = SshDirBox.Text.Trim();
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(this, $"Каталог не найден:\n{dir}", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings.SshDirectory = dir;
            _settings.Save();

            var result = SshDotSshImporter.Import(
                dir,
                _profiles,
                _knownHosts,
                importConfig: ImportConfigBox.IsChecked == true,
                importKnownHosts: ImportKnownHostsBox.IsChecked == true);

            _onProfilesChanged?.Invoke();

            SshImportStatus.Text =
                $"config: найдено {result.ConfigHostsFound}, добавлено {result.ProfilesAdded}, пропущено {result.ProfilesSkipped}; " +
                $"known_hosts: {result.KnownHostsImported}";

            MessageBox.Show(
                this,
                $"Импорт из:\n{result.SshDirectory}\n\n" +
                $"Host в config: {result.ConfigHostsFound}\n" +
                $"Профилей добавлено: {result.ProfilesAdded}\n" +
                $"Пропущено (уже есть / pattern): {result.ProfilesSkipped}\n" +
                $"Записей known_hosts: {result.KnownHostsImported}",
                "Manta — импорт .ssh",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            AppLog.Info(
                $"SSH import dir={result.SshDirectory} added={result.ProfilesAdded} skipped={result.ProfilesSkipped} kh={result.KnownHostsImported}");
        }
        catch (Exception ex)
        {
            AppLog.Error("SSH import failed", ex);
            MessageBox.Show(this, ex.Message, "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void AddVault_Click(object sender, RoutedEventArgs e) => EditVault(null);

    private void EditVault_Click(object sender, RoutedEventArgs e)
    {
        if (VaultList.SelectedItem is VaultCredential selected)
            EditVault(selected);
    }

    private void VaultList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (VaultList.SelectedItem is VaultCredential selected)
            EditVault(selected);
    }

    private void DeleteVault_Click(object sender, RoutedEventArgs e)
    {
        if (VaultList.SelectedItem is not VaultCredential selected)
            return;

        var ask = MessageBox.Show(
            this,
            $"Удалить «{selected.DisplayTitle}» и пароль?",
            "Manta",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes)
            return;

        _vault.Delete(selected.Id);
        RefreshVault();
    }

    private void EditVault(VaultCredential? existing)
    {
        var dlg = new VaultEntryWindow(existing) { Owner = this };
        if (dlg.ShowDialog() != true)
            return;

        _vault.Upsert(dlg.Entry, dlg.Password, dlg.ClearPassword);
        RefreshVault();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _settings.SshDirectory = SshDirBox.Text.Trim();
        _settings.Save();
        Close();
    }
}
