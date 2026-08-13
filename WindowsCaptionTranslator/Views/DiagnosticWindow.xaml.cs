using System.Windows;

namespace WindowsCaptionTranslator.Views;

public partial class DiagnosticWindow : Window
{
    public DiagnosticWindow(string diagnosticText)
    {
        InitializeComponent();
        DiagnosticText.Text = diagnosticText;
    }

    private void OnCopy(object sender, RoutedEventArgs eventArgs) =>
        System.Windows.Clipboard.SetText(DiagnosticText.Text);

    private void OnClose(object sender, RoutedEventArgs eventArgs) => Close();
}
