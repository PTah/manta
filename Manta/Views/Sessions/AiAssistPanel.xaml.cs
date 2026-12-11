using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Services;
using Manta.Services.Ai;

namespace Manta.Views.Sessions;

public partial class AiAssistPanel : UserControl
{
    private readonly AiConfigStore _store = new();
    private readonly AiChatClient _client = new();
    private CancellationTokenSource? _cts;
    private readonly ObservableCollection<string> _pending = [];

    public Func<string>? GetTerminalContext { get; set; }
    public Action<string>? RunCommand { get; set; }
    public bool SessionConsent => ConsentBox.IsChecked == true;

    public AiAssistPanel()
    {
        InitializeComponent();
        CommandsList.ItemsSource = _pending;
    }

    public void ResetConsent()
    {
        ConsentBox.IsChecked = false;
        _pending.Clear();
        ReplyBox.Text = string.Empty;
        CancelInFlight();
    }

    private void PromptBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Ask_Click(sender, e);
        }
    }

    private async void Ask_Click(object sender, RoutedEventArgs e)
    {
        var cfg = _store.Load();
        if (!cfg.EnabledGlobally)
        {
            UiErrors.Show("Manta — ИИ", "ИИ выключен глобально. Включите в Настройках → ИИ.", owner: Window.GetWindow(this));
            return;
        }

        if (!SessionConsent)
        {
            UiErrors.Show("Manta — ИИ", "Отметьте «Разрешить ИИ для этой вкладки».", owner: Window.GetWindow(this));
            return;
        }

        var question = PromptBox.Text.Trim();
        if (string.IsNullOrEmpty(question))
            return;

        CancelInFlight();
        _cts = new CancellationTokenSource();
        StopButton.IsEnabled = true;
        ReplyBox.Text = "Запрос…";
        _pending.Clear();

        try
        {
            var rawCtx = GetTerminalContext?.Invoke() ?? string.Empty;
            var ctx = SecretRedactor.Redact(rawCtx);
            if (ctx.Length > cfg.MaxContextChars)
                ctx = ctx[^cfg.MaxContextChars..];

            var system =
                "Ты помощник администратора в SSH-терминале. Отвечай кратко по-русски. " +
                "Команды для выполнения предлагай только в блоках ```bash ... ``` по одной команде на строку. " +
                "Не выдумывай факты о сервере — опирайся на контекст вывода. Не проси пароли.";

            var user =
                "Контекст вывода терминала (секреты замаскированы):\n```\n" + ctx + "\n```\n\nВопрос:\n" + question;

            var reply = await _client.CompleteAsync(cfg, _store.GetApiKey(), system, user, _cts.Token);
            ReplyBox.Text = reply;
            var cmds = AiCommandParser.ExtractCommands(reply).ToList();
            if (cmds.Count == 0)
            {
                ReplyBox.Text += "\n\n(Команд в ответе не найдено — можно скопировать вручную.)";
            }
            else if (cfg.AutoExecuteCommands && SessionConsent)
            {
                ReplyBox.Text += "\n\n[auto] команды отправлены в терминал без подтверждения.";
                foreach (var cmd in cmds)
                    RunCommand?.Invoke(cmd.EndsWith('\n') ? cmd : cmd + "\n");
            }
            else
            {
                foreach (var cmd in cmds)
                    _pending.Add(cmd);
            }
        }
        catch (OperationCanceledException)
        {
            ReplyBox.Text = "Отменено.";
        }
        catch (Exception ex)
        {
            ReplyBox.Text = "Ошибка: " + ex.Message;
            UiErrors.Show("Manta — ИИ", "Запрос к модели не удался.", ex, Window.GetWindow(this));
        }
        finally
        {
            StopButton.IsEnabled = false;
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => CancelInFlight();

    private void RunCmd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string cmd })
            return;
        if (!SessionConsent)
        {
            UiErrors.Show("Manta — ИИ", "Согласие на вкладку снято.", owner: Window.GetWindow(this));
            return;
        }

        RunCommand?.Invoke(cmd.EndsWith('\n') ? cmd : cmd + "\n");
        _pending.Remove(cmd);
    }

    private void SkipCmd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string cmd })
            _pending.Remove(cmd);
    }

    private void CancelInFlight()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
        StopButton.IsEnabled = false;
    }
}
