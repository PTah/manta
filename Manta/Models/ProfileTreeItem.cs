using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Manta.Services;

namespace Manta.Models;

/// <summary>Узел дерева сессий: группа или профиль.</summary>
public sealed class ProfileTreeItem : INotifyPropertyChanged
{
    private bool _isExpanded = true;

    public string Title { get; init; } = string.Empty;
    public bool IsGroup { get; init; }

    /// <summary>Имя группы (Category). Для «Без группы» — пустая строка.</summary>
    public string GroupKey { get; init; } = string.Empty;

    public ConnectionProfile? Profile { get; init; }
    public List<ProfileTreeItem> Children { get; init; } = [];

    public ImageSource Icon =>
        IsGroup ? ProfileIconService.GetFolderImage() : ProfileIconService.Resolve(Profile);

    public FontWeight TitleFontWeight => IsGroup ? FontWeights.SemiBold : FontWeights.Normal;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
                return;
            _isExpanded = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
