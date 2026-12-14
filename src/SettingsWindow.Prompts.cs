using System.Collections.ObjectModel;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace RecordSummary;

public partial class SettingsWindow
{
    public ObservableCollection<SavedPrompt> Prompts { get; } = [SavedPrompt.Standard()];
    readonly ObservableCollection<PromptPurpose> _purposes = [];

    void OpenPrompts_Click(object sender, RoutedEventArgs e) => Nav.SelectedItem = PromptsNav;

    void LoadPrompts(PromptLibrary library)
    {
        foreach (var prompt in library.Templates) Prompts.Add(prompt);
        PromptList.ItemsSource = DefaultPromptCombo.ItemsSource = Prompts;
        DefaultPromptCombo.SelectedItem = Prompts.FirstOrDefault(p => p.Id == library.DefaultPromptId) ?? Prompts[0];
        PromptList.SelectedItem = DefaultPromptCombo.SelectedItem;
        foreach (var purpose in library.Purposes) _purposes.Add(purpose);
        PurposeList.ItemsSource = _purposes;
    }

    // После «Применить» пользователь может продолжить редактирование и нажать «Отмена».
    // Не отдаём трею объекты, с которыми работает редактор.
    PromptLibrary CollectPrompts() => new()
    {
        Templates = Prompts.Where(p => !p.IsStandard)
            .Select(p => new SavedPrompt { Id = p.Id, Name = p.Name.Trim(), Text = p.Text.Trim() }).ToList(),
        DefaultPromptId = (string?)DefaultPromptCombo.SelectedValue ?? "",
        Purposes = _purposes.Select(p => new PromptPurpose { Name = p.Name.Trim(), PromptId = p.PromptId }).ToList(),
    };

    void PromptList_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        bool standard = PromptList.SelectedItem is not SavedPrompt { IsStandard: false };
        DeletePrompt.IsEnabled = !standard;
        PromptHelp.Text = standard
            ? "Типовой промт встроен в приложение. Для своих правок создайте копию."
            : "Транскрипт добавляется автоматически. Сохраните изменения кнопкой «Применить» или «ОК».";
    }

    static string UniqueName(string basis, IEnumerable<string> names)
    {
        var used = names.Select(n => n.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string name = basis;
        for (int n = 2; used.Contains(name); n++) name = $"{basis} {n}";
        return name;
    }

    void NewPrompt_Click(object sender, RoutedEventArgs e) => AddPrompt("Новый промт", "");

    void CopyPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (PromptList.SelectedItem is SavedPrompt source) AddPrompt($"Копия — {source.Name}", source.Text);
    }

    void AddPrompt(string name, string text)
    {
        var prompt = new SavedPrompt { Name = UniqueName(name, Prompts.Select(p => p.Name)), Text = text };
        Prompts.Add(prompt);
        PromptList.SelectedItem = prompt;
        PromptList.ScrollIntoView(prompt);
        PromptNameBox.Focus();
        PromptNameBox.SelectAll();
    }

    void DeletePrompt_Click(object sender, RoutedEventArgs e)
    {
        if (PromptList.SelectedItem is not SavedPrompt { IsStandard: false } prompt) return;
        var used = _purposes.Where(p => p.PromptId == prompt.Id).Select(p => p.Name).ToList();
        if (DefaultPromptCombo.SelectedItem == prompt) used.Insert(0, PromptPurpose.DefaultName);
        if (used.Count > 0)
        {
            MessageBox.Show(this, $"Сначала выберите другой промт для «{string.Join("», «", used)}».", "Промт используется");
            return;
        }
        Prompts.Remove(prompt);
        PromptList.SelectedItem = DefaultPromptCombo.SelectedItem;
    }

    void NewPurpose_Click(object sender, RoutedEventArgs e)
    {
        if (PromptList.SelectedItem is not SavedPrompt prompt) return;
        var purpose = new PromptPurpose
        {
            Name = UniqueName("Новое назначение", _purposes.Select(p => p.Name)),
            PromptId = prompt.Id,
        };
        _purposes.Add(purpose);
        PurposeList.UpdateLayout();
        if (PurposeList.ItemContainerGenerator.ContainerFromItem(purpose) is FrameworkElement row)
        {
            row.BringIntoView();
            row.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
            if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox box) box.SelectAll();
        }
    }

    void DeletePurpose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PromptPurpose purpose }) _purposes.Remove(purpose);
    }

    bool ValidatePrompts()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Prompts)
        {
            if (string.IsNullOrWhiteSpace(p.Name) || !names.Add(p.Name.Trim()))
                return Warn("У каждого промта должно быть своё непустое название.", p);
            if (string.IsNullOrWhiteSpace(p.Text)) return Warn($"Введите текст промта «{p.Name}».", p);
        }
        names.Clear();
        names.Add(PromptPurpose.DefaultName);
        foreach (var purpose in _purposes)
        {
            if (string.IsNullOrWhiteSpace(purpose.Name) || !names.Add(purpose.Name.Trim()))
                return Warn("Укажите разные названия назначений. «По умолчанию» уже занято.");
            if (!Prompts.Any(p => p.Id == purpose.PromptId))
                return Warn($"Выберите промт для «{purpose.Name}».");
        }
        return true;

        bool Warn(string message, SavedPrompt? prompt = null)
        {
            Nav.SelectedItem = PromptsNav;
            if (prompt != null) PromptList.SelectedItem = prompt;
            MessageBox.Show(this, message, "Промты", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }
}
