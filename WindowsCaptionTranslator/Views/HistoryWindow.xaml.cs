using System.Windows;
using WindowsCaptionTranslator.Services;

namespace WindowsCaptionTranslator.Views;

public partial class HistoryWindow : Window
{
    private readonly TranslationHistory _history;

    public HistoryWindow(TranslationHistory history)
    {
        InitializeComponent();
        _history = history;
        _history.Changed += OnHistoryChanged;
        Closed += (_, _) => _history.Changed -= OnHistoryChanged;
        Refresh();
    }

    private void OnHistoryChanged(object? sender, EventArgs eventArgs) =>
        Dispatcher.BeginInvoke(Refresh);

    private void Refresh() => HistoryList.ItemsSource = _history.Items;
}
