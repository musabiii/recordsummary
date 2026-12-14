using System.ComponentModel;
using System.Text.Json.Serialization;

namespace RecordSummary;

public sealed class SavedPrompt : INotifyPropertyChanged
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name
    {
        get;
        set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Name)));
        }
    } = "";
    public string Text { get; set; } = "";
    public event PropertyChangedEventHandler? PropertyChanged;

    // В настройках хранится только ссылка на типовой промт, чтобы получать его обновления.
    [JsonIgnore] public bool IsStandard => Id == "";
    public static SavedPrompt Standard() => new() { Id = "", Name = "Типовой", Text = Summarizer.DefaultPrompt };
}

public sealed class PromptPurpose
{
    public const string DefaultName = "По умолчанию";
    public string Name { get; set; } = "";
    public string PromptId { get; set; } = "";
}

/// <summary>Снимок выбора на момент постановки звонка в очередь. Не меняет настройки других звонков.</summary>
public sealed record PromptChoice(string Purpose, string Name, string Text);

public sealed class PromptLibrary
{
    public List<SavedPrompt> Templates { get; set; } = [];
    public string DefaultPromptId { get; set; } = "";
    public List<PromptPurpose> Purposes { get; set; } = [];

    public void ImportLegacy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        bool fromSinglePrompt = Templates.Count == 0 && string.IsNullOrEmpty(DefaultPromptId);
        var prompt = Templates.FirstOrDefault(p => p.Text == text);
        if (prompt == null)
        {
            const string baseName = "Мой промт";
            var names = Templates.Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = baseName;
            for (int n = 2; names.Contains(name); n++) name = $"{baseName} {n}";
            prompt = new SavedPrompt { Name = name, Text = text };
            Templates.Add(prompt);
        }

        if (fromSinglePrompt) DefaultPromptId = prompt.Id;
    }

    public PromptChoice Default() => Resolve(PromptPurpose.DefaultName, DefaultPromptId);

    public IEnumerable<PromptChoice> Choices()
    {
        yield return Default();
        foreach (var purpose in Purposes) yield return Resolve(purpose.Name, purpose.PromptId);
    }

    PromptChoice Resolve(string purpose, string id)
    {
        var prompt = Templates.FirstOrDefault(p => p.Id == id) ?? SavedPrompt.Standard();
        return new(purpose, prompt.Name, prompt.Text);
    }
}
