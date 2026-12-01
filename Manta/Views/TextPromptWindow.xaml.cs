using System.Windows;

namespace Manta.Views;

public partial class TextPromptWindow : Window
{
    public string Value { get; private set; } = string.Empty;

    public TextPromptWindow(string title, string prompt, string initial = "")
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        ValueBox.Text = initial;
        Loaded += (_, _) =>
        {
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Value = ValueBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(Value))
        {
            MessageBox.Show(this, "Введите значение.", "Manta", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
