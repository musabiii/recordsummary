using System.Windows;
using System.Windows.Controls;
using Visibility = System.Windows.Visibility;

namespace RecordSummary;

public partial class ExpensesWindow : Window
{
    List<ApiExpense> _entries = [];

    public ExpensesWindow()
    {
        InitializeComponent();
        WindowFit.Fit(this);
        Loaded += async (_, _) => await RefreshAsync();
    }

    async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    async Task RefreshAsync()
    {
        RefreshButton.IsEnabled = false;
        try
        {
            _entries = await Task.Run(ApiExpenses.Load);
            ShowRows();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Окно расходов API: {e.Message}");
            EmptyText.Text = "Не удалось открыть журнал расходов.";
            EmptyText.Visibility = Visibility.Visible;
        }
        finally { RefreshButton.IsEnabled = true; }
    }

    void Selection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ExpenseGrid != null) ShowRows();
    }

    void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (PromptColumn == null || CompletionColumn == null) return;
        PromptColumn.Visibility = CompletionColumn.Visibility = e.NewSize.Width >= 800
            ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowRows()
    {
        var today = DateTime.Today;
        var start = PeriodBox.SelectedIndex switch
        {
            1 => new DateTime(today.Year, today.Month, 1),
            2 => today.AddDays(-29),
            _ => DateTime.MinValue,
        };
        var entries = _entries.Where(e => e.Date.LocalDateTime >= start).ToList();
        bool byModel = GroupBox.SelectedIndex == 0;
        ModelColumn.Visibility = byModel ? Visibility.Visible : Visibility.Collapsed;
        ExpenseGrid.ItemsSource = entries.GroupBy(e => (e.Provider, Model: byModel ? e.Model : ""))
            .Select(g => new ExpenseRow(g.Key.Provider, g.Key.Model, g.Count(),
                g.Any(e => e.PromptTokens.HasValue) ? g.Sum(e => e.PromptTokens ?? 0L) : null,
                g.Any(e => e.CompletionTokens.HasValue) ? g.Sum(e => e.CompletionTokens ?? 0L) : null,
                g.Any(e => e.Rubles.HasValue) ? g.Sum(e => e.Rubles ?? 0m) : null,
                g.Count(e => !e.Rubles.HasValue)))
            .OrderByDescending(row => row.Rubles).ThenBy(row => row.Provider).ThenBy(row => row.Model).ToArray();
        var priced = entries.Where(e => e.Rubles.HasValue).ToList();
        int unpriced = entries.Count - priced.Count;
        TotalText.Text = priced.Count == 0 ? "—" : ApiExpenses.FormatRubles(priced.Sum(e => e.Rubles!.Value));
        System.Windows.Automation.AutomationProperties.SetName(TotalText, $"Всего за период: {TotalText.Text}");
        RequestsText.Text = $"Запросов: {entries.Count.ToString("N0", ApiExpenses.Russian)}"
            + (unpriced > 0 ? $" · Без стоимости: {unpriced.ToString("N0", ApiExpenses.Russian)}" : "");
        UnpricedColumn.Visibility = unpriced > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _entries.Count == 0 ? "Здесь появятся расходы на запросы API." : "За этот период запросов нет.";
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    sealed record ExpenseRow(string Provider, string Model, int Requests, long? PromptTokens, long? CompletionTokens,
        decimal? Rubles, int Unpriced)
    {
        public string Total => Rubles is decimal value ? ApiExpenses.FormatRubles(value) : "—";
        public string TokenDetails => (Model.Length > 0 ? Model + Environment.NewLine : "") +
            $"Входные токены: {Tokens(PromptTokens)} · Выходные токены: {Tokens(CompletionTokens)}";

        static string Tokens(long? count) => count?.ToString("N0", ApiExpenses.Russian) ?? "—";
    }
}
