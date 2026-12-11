using System.IO.Ports;
using System.Windows;
using System.Windows.Controls;
using Manta.Models;
using Manta.Services;

namespace Manta.Views;

public partial class ProfileEditWindow : Window
{
    private readonly VaultStore _vault;
    private bool _ready;
    private bool _suppressVaultSelect;
    private bool _suppressIconSelect;
    private string? _pendingCustomIconId;

    public ConnectionProfile Profile { get; private set; }
    public string? Password { get; private set; }
    public string? Passphrase { get; private set; }
    public string? ProxyPassword { get; private set; }
    public bool ClearPassword { get; private set; }
    public bool ClearPassphrase { get; private set; }
    public bool ClearProxyPassword { get; private set; }

    public ProfileEditWindow(
        ConnectionProfile? existing = null,
        IEnumerable<string>? categories = null,
        VaultStore? vault = null,
        IEnumerable<ConnectionProfile>? jumpCandidates = null)
    {
        InitializeComponent();
        _vault = vault ?? new VaultStore();
        Profile = existing?.Clone() ?? new ConnectionProfile();

        CategoryBox.ItemsSource = (categories ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _vault.Reload();
        VaultBox.ItemsSource = _vault.All.ToList();
        IconList.ItemsSource = ProfileIconService.BuiltinsWithImages().ToList();

        var jumps = (jumpCandidates ?? [])
            .Where(p => p.Kind == ConnectionKind.Ssh && p.Id != Profile.Id)
            .OrderBy(p => p.DisplayTitle, StringComparer.OrdinalIgnoreCase)
            .ToList();
        JumpBox.Items.Clear();
        JumpBox.Items.Add(new JumpChoice { Title = "(нет)", Profile = null });
        foreach (var j in jumps)
            JumpBox.Items.Add(new JumpChoice { Title = j.DisplayTitle, Profile = j });
        JumpBox.DisplayMemberPath = nameof(JumpChoice.Title);

        LoadFromProfile();
        _ready = true;
        UpdateVisibility();
        UpdateVaultHint();
        RefreshIconUi();
        AppLog.Info($"ProfileEditWindow opened (edit={existing is not null}, vaultId={Profile.VaultCredentialId})");
    }

    private sealed class JumpChoice
    {
        public string Title { get; set; } = string.Empty;
        public ConnectionProfile? Profile { get; set; }
    }

    private void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void LoadFromProfile()
    {
        NameBox.Text = Profile.Name;
        CategoryBox.Text = Profile.Category ?? string.Empty;
        HostBox.Text = Profile.Host;
        PortBox.Text = Profile.Port > 0
            ? Profile.Port.ToString()
            : ConnectionProfile.DefaultPort(Profile.Kind).ToString();
        UserBox.Text = Profile.Username;
        KeyPathBox.Text = Profile.PrivateKeyPath ?? string.Empty;

        SelectKind(Profile.Kind);
        AuthBox.SelectedIndex = Profile.Auth == AuthKind.PrivateKey ? 1 : 0;
        RdpClipboardBox.IsChecked = Profile.RdpRedirectClipboard;
        RdpDrivesBox.IsChecked = Profile.RdpRedirectDrives;
        RefreshComPorts();
        ComPortBox.Text = Profile.ComPort ?? string.Empty;
        BaudBox.Text = (Profile.BaudRate <= 0 ? 9600 : Profile.BaudRate).ToString();
        SelectComboText(DataBitsBox, (Profile.DataBits <= 0 ? 8 : Profile.DataBits).ToString());
        SelectComboText(ParityBox, string.IsNullOrWhiteSpace(Profile.Parity) ? "None" : Profile.Parity);
        SelectComboText(StopBitsBox, string.IsNullOrWhiteSpace(Profile.StopBits) ? "One" : Profile.StopBits);
        ShareBox.Text = Profile.ShareOrBucket ?? string.Empty;
        SmbDomainBox.Text = Profile.SmbDomain ?? string.Empty;
        FtpSslBox.IsChecked = Profile.FtpUseSsl;
        S3RegionBox.Text = string.IsNullOrWhiteSpace(Profile.S3Region) ? "us-east-1" : Profile.S3Region;
        S3UrlBox.Text = Profile.S3ServiceUrl ?? string.Empty;

        SelectProxyKind(Profile.ProxyKind);
        ProxyHostBox.Text = Profile.ProxyHost ?? string.Empty;
        ProxyPortBox.Text = Profile.ProxyPort > 0 ? Profile.ProxyPort.ToString() : "1080";
        ProxyUserBox.Text = Profile.ProxyUsername ?? string.Empty;
        SelectJump(Profile.JumpProfileId);

        _suppressVaultSelect = true;
        try
        {
            VaultCredential? match = null;
            if (Profile.VaultCredentialId is Guid vaultId && vaultId != Guid.Empty)
                match = _vault.All.FirstOrDefault(v => v.Id == vaultId);
            else if (!string.IsNullOrWhiteSpace(Profile.Username))
            {
                var byUser = _vault.All
                    .Where(v => string.Equals(v.Username, Profile.Username, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (byUser.Count == 1)
                {
                    match = byUser[0];
                    Profile.VaultCredentialId = match.Id;
                }
            }

            VaultBox.SelectedItem = match;
        }
        finally
        {
            _suppressVaultSelect = false;
        }

        SelectBuiltinInList(Profile.IconId);
        UpdateSecretHint();
        UpdateVisibility();
    }

    private void SelectBuiltinInList(string? iconId)
    {
        _suppressIconSelect = true;
        try
        {
            iconId = ProfileIconService.NormalizeIconId(iconId);
            if (iconId is not null &&
                iconId.StartsWith(ProfileIconService.BuiltinPrefix, StringComparison.OrdinalIgnoreCase) &&
                IconList.ItemsSource is IEnumerable<ProfileIconInfo> items)
            {
                var key = iconId[ProfileIconService.BuiltinPrefix.Length..];
                IconList.SelectedItem = items
                    .FirstOrDefault(b => string.Equals(b.Id, key, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                IconList.SelectedItem = null;
            }
        }
        finally
        {
            _suppressIconSelect = false;
        }
    }

    private void RefreshIconUi()
    {
        var draft = Profile.Clone();
        draft.Kind = SelectedKind();
        IconPreview.Source = ProfileIconService.Resolve(draft);

        var id = ProfileIconService.NormalizeIconId(Profile.IconId);
        if (id is null)
            IconHint.Text = "По типу подключения";
        else if (id.StartsWith(ProfileIconService.BuiltinPrefix, StringComparison.OrdinalIgnoreCase))
            IconHint.Text = "Встроенная: " + id[ProfileIconService.BuiltinPrefix.Length..];
        else if (id.StartsWith(ProfileIconService.CustomPrefix, StringComparison.OrdinalIgnoreCase))
            IconHint.Text = "Свой файл";
        else
            IconHint.Text = id;
    }

    private void IconList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressIconSelect)
            return;

        if (IconList.SelectedItem is ProfileIconInfo info)
        {
            // Старый custom можно удалить после сохранения — пока только сменить id.
            Profile.IconId = ProfileIconService.BuiltinId(info.Id);
            _pendingCustomIconId = null;
            RefreshIconUi();
        }
    }

    private void BrowseIcon_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Иконка профиля",
            Filter = "Изображения|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.svg|Все файлы|*.*"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            var newId = ProfileIconService.ImportCustomIcon(dlg.FileName);
            var previous = Profile.IconId;
            Profile.IconId = newId;
            _pendingCustomIconId = newId;

            _suppressIconSelect = true;
            IconList.SelectedItem = null;
            _suppressIconSelect = false;

            // Не удаляем previous сразу: пользователь может нажать Отмена.
            if (previous is not null &&
                previous.StartsWith(ProfileIconService.CustomPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(previous, newId, StringComparison.OrdinalIgnoreCase))
            {
                // Пометим на замену при Save — храним в Tag временно через поле Profile clone only.
            }

            RefreshIconUi();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — иконка", "Не удалось загрузить файл.", ex, this);
        }
    }

    private void AutoIcon_Click(object sender, RoutedEventArgs e)
    {
        Profile.IconId = null;
        _suppressIconSelect = true;
        IconList.SelectedItem = null;
        _suppressIconSelect = false;
        RefreshIconUi();
    }

    private void SelectKind(ConnectionKind kind)
    {
        var want = kind.ToString();
        foreach (ComboBoxItem item in KindBox.Items)
        {
            if (item.Tag is string tag && string.Equals(tag, want, StringComparison.OrdinalIgnoreCase))
            {
                KindBox.SelectedItem = item;
                return;
            }
        }
        KindBox.SelectedIndex = 0;
    }

    private ConnectionKind SelectedKind()
    {
        if (KindBox.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            return tag.ToLowerInvariant() switch
            {
                "ssh" => ConnectionKind.Ssh,
                "telnet" => ConnectionKind.Telnet,
                "serial" => ConnectionKind.Serial,
                "vnc" => ConnectionKind.Vnc,
                "ftp" => ConnectionKind.Ftp,
                "smb" => ConnectionKind.Smb,
                "s3" => ConnectionKind.S3,
                _ => ConnectionKind.Rdp
            };
        }
        return ConnectionKind.Rdp;
    }

    private void KindBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
            return;
        UpdateVisibility();
        if (ProfileIconService.NormalizeIconId(Profile.IconId) is null)
            RefreshIconUi();
    }

    private void RefreshComPorts_Click(object sender, RoutedEventArgs e) => RefreshComPorts();

    private void RefreshComPorts()
    {
        if (ComPortBox is null)
            return;
        var current = ComPortBox.Text;
        ComPortBox.Items.Clear();
        try
        {
            foreach (var p in SerialPort.GetPortNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                ComPortBox.Items.Add(p);
        }
        catch { /* ignore */ }
        ComPortBox.Text = current;
    }

    private static void SelectComboText(ComboBox box, string value)
    {
        foreach (var item in box.Items)
        {
            var text = item switch
            {
                ComboBoxItem cbi => cbi.Content?.ToString(),
                string s => s,
                _ => item?.ToString()
            };
            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        box.Text = value;
    }

    private static string ComboText(ComboBox box, string fallback)
    {
        if (box.SelectedItem is ComboBoxItem { Content: not null } cbi)
            return cbi.Content.ToString()!.Trim();
        if (!string.IsNullOrWhiteSpace(box.Text))
            return box.Text.Trim();
        return fallback;
    }

    private static void SetVis(UIElement? el, bool visible)
    {
        if (el is not null)
            el.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AuthBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (!_ready || KindBox is null || AuthBox is null || SshAuthPanel is null || PortBox is null)
            return;
        if (KeyPathLabel is null || KeyPathPanel is null || PassphraseLabel is null ||
            PassphraseBox is null || ClearPassphraseBox is null)
            return;

        var kind = SelectedKind();
        var isSsh = kind == ConnectionKind.Ssh;
        var isRdp = kind == ConnectionKind.Rdp;
        var isSerial = kind == ConnectionKind.Serial;
        var isTelnet = kind == ConnectionKind.Telnet;
        var isVnc = kind == ConnectionKind.Vnc;
        var isFm = kind is ConnectionKind.Ftp or ConnectionKind.Smb or ConnectionKind.S3;
        var needsUser = isRdp || isSsh || isVnc || isFm;
        var needsPassword = isRdp || isSsh || isVnc || isFm;

        SshAuthPanel.Visibility = isSsh ? Visibility.Visible : Visibility.Collapsed;
        if (SshNetPanel is not null)
            SshNetPanel.Visibility = isSsh ? Visibility.Visible : Visibility.Collapsed;
        if (RdpOptionsPanel is not null)
            RdpOptionsPanel.Visibility = isRdp ? Visibility.Visible : Visibility.Collapsed;
        if (SerialOptionsPanel is not null)
            SerialOptionsPanel.Visibility = isSerial ? Visibility.Visible : Visibility.Collapsed;
        if (FmOptionsPanel is not null)
            FmOptionsPanel.Visibility = isFm ? Visibility.Visible : Visibility.Collapsed;
        if (HostPortPanel is not null)
            HostPortPanel.Visibility = isSerial ? Visibility.Collapsed : Visibility.Visible;

        if (ShareLabel is not null)
            ShareLabel.Text = kind == ConnectionKind.S3 ? "Bucket" : kind == ConnectionKind.Smb ? "Share" : "Начальный путь (опц.)";
        var showShare = kind is ConnectionKind.Smb or ConnectionKind.S3;
        if (ShareBox is not null)
            ShareBox.Visibility = showShare || kind == ConnectionKind.Ftp ? Visibility.Visible : Visibility.Collapsed;
        if (ShareLabel is not null)
            ShareLabel.Visibility = ShareBox?.Visibility ?? Visibility.Collapsed;
        SetVis(SmbDomainLabel, kind == ConnectionKind.Smb);
        SetVis(SmbDomainBox, kind == ConnectionKind.Smb);
        SetVis(FtpSslBox, kind == ConnectionKind.Ftp);
        SetVis(S3RegionLabel, kind == ConnectionKind.S3);
        SetVis(S3RegionBox, kind == ConnectionKind.S3);
        SetVis(S3UrlLabel, kind == ConnectionKind.S3);
        SetVis(S3UrlBox, kind == ConnectionKind.S3);

        UserBox.IsEnabled = needsUser || isTelnet;
        if (kind == ConnectionKind.S3 && UserBox is not null)
            PasswordLabel.Text = "Secret Key (пусто — не менять)";
        else if (PasswordLabel is not null)
            PasswordLabel.Text = "Пароль (оставьте пустым, чтобы не менять)";
        PasswordLabel.Visibility = needsPassword ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.Visibility = needsPassword ? Visibility.Visible : Visibility.Collapsed;
        ClearPasswordBox.Visibility = needsPassword ? Visibility.Visible : Visibility.Collapsed;
        UpdateProxyFieldsVisibility();

        var def = ConnectionProfile.DefaultPort(kind).ToString();
        if (!isSerial)
        {
            var known = new HashSet<string>(StringComparer.Ordinal) { "22", "23", "21", "445", "443", "3389", "5900", "0" };
            if (string.IsNullOrWhiteSpace(PortBox.Text) || known.Contains(PortBox.Text.Trim()))
                PortBox.Text = def;
        }

        if (!isSsh)
            return;

        var keyAuth = AuthBox.SelectedIndex == 1;
        var keyVis = keyAuth ? Visibility.Visible : Visibility.Collapsed;
        KeyPathLabel.Visibility = keyVis;
        KeyPathPanel.Visibility = keyVis;
        PassphraseLabel.Visibility = keyVis;
        PassphraseBox.Visibility = keyVis;
        ClearPassphraseBox.Visibility = keyVis;
    }

    private void VaultBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressVaultSelect)
            return;

        if (VaultBox.SelectedItem is VaultCredential entry)
            ApplyVaultEntry(entry, fillPasswordBox: false);
        else
        {
            Profile.VaultCredentialId = null;
            UpdateVaultHint();
            UpdateSecretHint();
        }
    }

    private void ApplyVault_Click(object sender, RoutedEventArgs e)
    {
        if (VaultBox.SelectedItem is not VaultCredential entry)
        {
            MessageBox.Show(this, "Выберите учётку из хранилища.", "Manta", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ApplyVaultEntry(entry, fillPasswordBox: true);
    }

    private void ApplyVaultEntry(VaultCredential entry, bool fillPasswordBox)
    {
        Profile.VaultCredentialId = entry.Id;
        UserBox.Text = entry.Username;

        if (fillPasswordBox)
        {
            var pwd = _vault.GetPassword(entry.Id);
            if (!string.IsNullOrEmpty(pwd))
            {
                PasswordBox.Password = pwd;
                ClearPasswordBox.IsChecked = false;
            }
            else
            {
                MessageBox.Show(
                    this,
                    $"Учётка «{entry.DisplayTitle}» связана, но в хранилище нет пароля.\n" +
                    "Откройте Настройки → хранилище и задайте пароль для этой учётки.",
                    "Manta — хранилище",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        if (string.IsNullOrWhiteSpace(NameBox.Text))
            NameBox.Text = entry.Title;

        UpdateVaultHint();
        UpdateSecretHint();
    }

    private void UpdateVaultHint()
    {
        if (VaultLinkHint is null)
            return;

        if (Profile.VaultCredentialId is Guid id && id != Guid.Empty)
        {
            var title = (VaultBox.SelectedItem as VaultCredential)?.DisplayTitle ?? id.ToString("N")[..8];
            VaultLinkHint.Text =
                $"Связано с хранилищем: {title}. При подключении пароль берётся оттуда — запроса пароля не будет.";
        }
        else
        {
            VaultLinkHint.Text =
                "Если выбрать учётку — профиль сохранит связь (VaultCredentialId). Пароль при подключении читается из vault.";
        }
    }

    private void UpdateSecretHint()
    {
        if (Profile.VaultCredentialId is Guid id && id != Guid.Empty)
        {
            SecretHint.Text =
                "Пароль профиля необязателен: при подключении используется учётка из хранилища (DPAPI).";
            return;
        }

        SecretHint.Text = Profile.HasPasswordSecret || Profile.HasPassphraseSecret
            ? "Секреты профиля уже сохранены через DPAPI. Пустое поле пароля/passphrase не затирает их."
            : "Пароли профиля шифруются DPAPI (CurrentUser) и не пишутся в profiles.json.";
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
        // Убрать только что импортированный custom, если отмена.
        if (_pendingCustomIconId is not null &&
            string.Equals(Profile.IconId, _pendingCustomIconId, StringComparison.OrdinalIgnoreCase))
        {
            ProfileIconService.DeleteCustomIcon(_pendingCustomIconId);
        }

        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var kind = SelectedKind();
        if (kind == ConnectionKind.Serial)
        {
            var com = (ComPortBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(com))
            {
                MessageBox.Show(this, "Укажите COM-порт.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else if (kind != ConnectionKind.S3 && string.IsNullOrWhiteSpace(HostBox.Text))
        {
            MessageBox.Show(this, "Укажите хост.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if ((kind is ConnectionKind.Rdp or ConnectionKind.Ssh or ConnectionKind.Vnc
                or ConnectionKind.Ftp or ConnectionKind.Smb or ConnectionKind.S3)
            && string.IsNullOrWhiteSpace(UserBox.Text))
        {
            MessageBox.Show(this, kind == ConnectionKind.S3 ? "Укажите Access Key (пользователь)." : "Укажите пользователя.",
                "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (kind == ConnectionKind.Smb && string.IsNullOrWhiteSpace(ShareBox.Text))
        {
            MessageBox.Show(this, "Укажите SMB share.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (kind == ConnectionKind.S3 && string.IsNullOrWhiteSpace(ShareBox.Text))
        {
            MessageBox.Show(this, "Укажите S3 bucket.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var port = ConnectionProfile.DefaultPort(kind);
        if (kind != ConnectionKind.Serial)
        {
            if (!int.TryParse(PortBox.Text.Trim(), out port) || port is < 1 or > 65535)
            {
                MessageBox.Show(this, "Некорректный порт.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        Profile.Name = NameBox.Text.Trim();
        Profile.Category = string.IsNullOrWhiteSpace(CategoryBox.Text) ? null : CategoryBox.Text.Trim();
        Profile.Kind = kind;
        Profile.Host = kind == ConnectionKind.Serial
            ? (ComPortBox.Text ?? string.Empty).Trim()
            : kind == ConnectionKind.S3 && string.IsNullOrWhiteSpace(HostBox.Text)
                ? "s3.amazonaws.com"
                : HostBox.Text.Trim();
        Profile.Port = port;
        Profile.Username = string.IsNullOrWhiteSpace(UserBox.Text) ? string.Empty : UserBox.Text.Trim();
        Profile.ShareOrBucket = string.IsNullOrWhiteSpace(ShareBox.Text) ? null : ShareBox.Text.Trim();
        Profile.SmbDomain = string.IsNullOrWhiteSpace(SmbDomainBox.Text) ? null : SmbDomainBox.Text.Trim();
        Profile.FtpUseSsl = FtpSslBox.IsChecked == true;
        Profile.S3Region = string.IsNullOrWhiteSpace(S3RegionBox.Text) ? null : S3RegionBox.Text.Trim();
        Profile.S3ServiceUrl = string.IsNullOrWhiteSpace(S3UrlBox.Text) ? null : S3UrlBox.Text.Trim();
        Profile.Auth = kind == ConnectionKind.Ssh && AuthBox.SelectedIndex == 1
            ? AuthKind.PrivateKey
            : AuthKind.Password;
        Profile.PrivateKeyPath = Profile.Auth == AuthKind.PrivateKey
            ? (string.IsNullOrWhiteSpace(KeyPathBox.Text) ? null : KeyPathBox.Text.Trim())
            : null;

        Profile.VaultCredentialId = VaultBox.SelectedItem is VaultCredential selected
            ? selected.Id
            : null;

        Profile.RdpRedirectClipboard = RdpClipboardBox.IsChecked == true;
        Profile.RdpRedirectDrives = RdpDrivesBox.IsChecked == true;

        Profile.ComPort = kind == ConnectionKind.Serial ? (ComPortBox.Text ?? string.Empty).Trim() : null;
        if (!int.TryParse(ComboText(BaudBox, "9600"), out var baud) || baud <= 0)
            baud = 9600;
        Profile.BaudRate = baud;
        if (!int.TryParse(ComboText(DataBitsBox, "8"), out var dataBits))
            dataBits = 8;
        Profile.DataBits = dataBits;
        Profile.Parity = ComboText(ParityBox, "None");
        Profile.StopBits = ComboText(StopBitsBox, "One");

        if (kind == ConnectionKind.Ssh)
        {
            Profile.ProxyKind = SelectedProxyKind();
            Profile.ProxyHost = string.IsNullOrWhiteSpace(ProxyHostBox.Text) ? null : ProxyHostBox.Text.Trim();
            if (!int.TryParse(ProxyPortBox.Text.Trim(), out var proxyPort) || proxyPort is < 1 or > 65535)
                proxyPort = 1080;
            Profile.ProxyPort = proxyPort;
            Profile.ProxyUsername = string.IsNullOrWhiteSpace(ProxyUserBox.Text) ? null : ProxyUserBox.Text.Trim();
            Profile.JumpProfileId = JumpBox.SelectedItem is JumpChoice { Profile: { } jp } ? jp.Id : null;

            if (Profile.ProxyKind != SshProxyKind.None && string.IsNullOrWhiteSpace(Profile.ProxyHost))
            {
                MessageBox.Show(this, "Укажите host proxy или выберите «Нет».", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            Profile.ProxyKind = SshProxyKind.None;
            Profile.ProxyHost = null;
            Profile.JumpProfileId = null;
        }

        // IconId уже в Profile.
        Profile.IconId = ProfileIconService.NormalizeIconId(Profile.IconId);

        if (Profile.Auth == AuthKind.PrivateKey && string.IsNullOrWhiteSpace(Profile.PrivateKeyPath))
        {
            MessageBox.Show(this, "Укажите путь к приватному ключу.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if ((kind is ConnectionKind.Rdp or ConnectionKind.Ssh or ConnectionKind.Vnc
                or ConnectionKind.Ftp or ConnectionKind.Smb or ConnectionKind.S3)
            && Profile.VaultCredentialId is Guid vaultId)
        {
            var entry = _vault.All.FirstOrDefault(v => v.Id == vaultId);
            if (entry is null)
            {
                MessageBox.Show(this, "Выбранная учётка хранилища больше не существует.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_vault.GetPassword(vaultId)) && string.IsNullOrEmpty(PasswordBox.Password) && !Profile.HasPasswordSecret)
            {
                MessageBox.Show(
                    this,
                    $"В хранилище «{entry.DisplayTitle}» нет пароля.\nЗадайте пароль в Настройки → хранилище или введите пароль в этом окне.",
                    "Manta",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
        }

        Password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password;
        Passphrase = string.IsNullOrEmpty(PassphraseBox.Password) ? null : PassphraseBox.Password;
        ProxyPassword = string.IsNullOrEmpty(ProxyPasswordBox.Password) ? null : ProxyPasswordBox.Password;
        ClearPassword = ClearPasswordBox.IsChecked == true;
        ClearPassphrase = ClearPassphraseBox.IsChecked == true;
        ClearProxyPassword = ClearProxyPasswordBox.IsChecked == true;
        _pendingCustomIconId = null;

        DialogResult = true;
        Close();
    }

    private void ProxyKindBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            UpdateProxyFieldsVisibility();
    }

    private void UpdateProxyFieldsVisibility()
    {
        if (ProxyFieldsPanel is null || ProxyKindBox is null)
            return;
        ProxyFieldsPanel.Visibility = SelectedProxyKind() == SshProxyKind.None
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void SelectProxyKind(SshProxyKind kind)
    {
        var tag = kind switch
        {
            SshProxyKind.Socks5 => "Socks5",
            SshProxyKind.Http => "Http",
            _ => "None"
        };
        foreach (ComboBoxItem item in ProxyKindBox.Items)
        {
            if (item.Tag is string t && string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))
            {
                ProxyKindBox.SelectedItem = item;
                return;
            }
        }
        ProxyKindBox.SelectedIndex = 0;
    }

    private SshProxyKind SelectedProxyKind()
    {
        if (ProxyKindBox.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            return tag.ToLowerInvariant() switch
            {
                "socks5" => SshProxyKind.Socks5,
                "http" => SshProxyKind.Http,
                _ => SshProxyKind.None
            };
        }
        return SshProxyKind.None;
    }

    private void SelectJump(Guid? jumpId)
    {
        JumpChoice? match = null;
        foreach (JumpChoice item in JumpBox.Items)
        {
            if (jumpId is Guid id && item.Profile?.Id == id)
            {
                match = item;
                break;
            }
        }
        JumpBox.SelectedItem = match ?? JumpBox.Items[0];
    }
}
