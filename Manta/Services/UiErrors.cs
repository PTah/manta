using System.Windows;
using System.Windows.Threading;

namespace Manta.Services;

/// <summary>Единый показ ошибок пользователю + запись в лог.</summary>
public static class UiErrors
{
    public static void Show(string title, string message, Exception? ex = null, Window? owner = null)
    {
        if (ex is not null)
            AppLog.Error(title + ": " + message, ex);
        else
            AppLog.Warn(title + ": " + message);

        var text = ex is null
            ? message
            : $"{message}\n\n{ex.Message}\n\nЛог: {AppLog.CurrentFile}";

        void ShowBox()
        {
            try
            {
                if (owner is not null)
                    MessageBox.Show(owner, text, title, MessageBoxButton.OK, MessageBoxImage.Warning);
                else
                    MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch
            {
                /* ignore UI failures */
            }
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            ShowBox();
            return;
        }

        if (dispatcher.CheckAccess())
            ShowBox();
        else
            dispatcher.BeginInvoke(ShowBox, DispatcherPriority.ApplicationIdle);
    }

    public static void Show(string title, Exception ex, Window? owner = null) =>
        Show(title, "Произошла ошибка.", ex, owner);
}
