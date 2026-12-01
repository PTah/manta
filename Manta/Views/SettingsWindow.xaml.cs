using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Models;
using Manta.Services;

namespace Manta.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly VaultStore _vault;

    public SettingsWindow(AppSettings settings, VaultStore vault)
    {
        InitializeComponent();
        _settings = settings;
        _vault = vault;

        ThemeBox.SelectedIndex = string.Equals(_settings.Theme, ThemeService.Light, StringComparison.OrdinalIgnoreCase)
            ? 1
            : 0;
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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
