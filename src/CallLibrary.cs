using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RecordSummary;

/// <summary>Блок саммари с номером исходной строки в Markdown.</summary>
public abstract record SummaryLine(int LineIndex);
public sealed record SummaryHeading(int LineIndex, string Text) : SummaryLine(LineIndex)
{
    public int Level { get; init; } = 2;
}
public sealed record SummaryBullet(int LineIndex, string Text) : SummaryLine(LineIndex);
public sealed record SummaryText(int LineIndex, string Text) : SummaryLine(LineIndex);
public sealed record SummaryTask(int LineIndex, bool Done, string Text, TimeSpan? At) : SummaryLine(LineIndex);
public sealed record SummaryRule(int LineIndex) : SummaryLine(LineIndex);
public sealed record SummaryTable(int LineIndex, string[] Headers, List<string[]> Rows) : SummaryLine(LineIndex);

/// <summary>Саммари в Markdown. Подпись приложения не входит в текст для показа и копирования.</summary>
public sealed class SummaryDoc
{
    internal const string TruncatedNotice = "Достигнут лимит ответа API. Саммари может быть неполным.";
    internal const string PurposePrefix = "Назначение: ";
    static readonly Regex Task = new(@"^\s*[-*] \[( |x|X)\] (.*?)\s*(?:\[(\d{1,2}:\d{2}(?::\d{2})?)\])?\s*$", RegexOptions.Compiled);
    static readonly Regex Bullet = new(@"^\s*(?:[-*]|\d+\.) (.*)$", RegexOptions.Compiled);
    static readonly Regex Heading = new(@"^ {0,3}(#{2,3})(?:[ \t]+(.*?)[ \t]+#+|[ \t]+#+|[ \t]+(.*))?$", RegexOptions.Compiled);

    readonly string _path;
    readonly string[] _lines;
    readonly int _bodyEnd;

    public string? Title { get; }
    public string? Expense { get; }
    public string? Purpose { get; }
    public bool Truncated { get; }
    public List<SummaryLine> Lines { get; } = [];

    SummaryDoc(string path)
    {
        _path = path;
        _lines = File.ReadAllLines(path);
        // Горизонтальные линии встречаются и в самом ответе. Отделяем только подпись в конце файла.
        int footer = Array.FindLastIndex(_lines, line => line.Trim() == "---");
        if (footer >= 0 && footer + 1 < _lines.Length && _lines[footer + 1].StartsWith("*Саммари: ") &&
            _lines.Skip(footer + 2).All(IsFooterLine))
        {
            _bodyEnd = footer;
            foreach (var line in _lines.Skip(footer + 2))
            {
                if (line.StartsWith("*" + ApiExpenses.SummaryPrefix)) Expense = line.Trim('*');
                if (line.StartsWith("*" + PurposePrefix)) Purpose = line.Trim('*');
                if (line == $"*{TruncatedNotice}*") Truncated = true;
            }
        }
        else _bodyEnd = _lines.Length;

        for (int i = 0; i < _bodyEnd; i++)
        {
            var line = _lines[i].TrimEnd();
            if (line.Length == 0) continue;
            if (line.TrimStart() == "---") { Lines.Add(new SummaryRule(i)); continue; }
            if (line.StartsWith("# "))
            {
                if (Title == null) Title = line[2..].Trim();
                else Lines.Add(new SummaryHeading(i, line[2..].Trim()));
                continue;
            }
            if (line.Contains('|') && ReadTable(i) is { } table)
            {
                Lines.Add(table);
                i += 1 + table.Rows.Count;   // пропускаем разметку столбцов и прочитанные строки
                continue;
            }
            var heading = Heading.Match(line);
            if (heading.Success)
            {
                var text = (heading.Groups[2].Success ? heading.Groups[2].Value : heading.Groups[3].Value).Trim();
                if (text.Length > 0)
                    Lines.Add(new SummaryHeading(i, text) { Level = heading.Groups[1].Length });
                continue;
            }
            var t = Task.Match(line);
            if (t.Success)
            {
                Lines.Add(new SummaryTask(i, t.Groups[1].Value != " ", t.Groups[2].Value.Trim(' ', '—', '-'), ParseTime(t.Groups[3].Value)));
                continue;
            }
            var b = Bullet.Match(line);
            Lines.Add(b.Success ? new SummaryBullet(i, b.Groups[1].Value) : new SummaryText(i, line.Trim()));
        }
    }

    static bool IsFooterLine(string line) => string.IsNullOrWhiteSpace(line) ||
        line.StartsWith("*" + ApiExpenses.SummaryPrefix) || line.StartsWith("*" + PurposePrefix) || line == $"*{TruncatedNotice}*";

    SummaryTable? ReadTable(int start)
    {
        if (start + 1 >= _bodyEnd || !_lines[start + 1].Contains('|')) return null;
        var columns = Cells(_lines[start + 1]);
        if (!columns.All(c => Regex.IsMatch(c, @"^:?-+:?$"))) return null;
        var headers = Cells(_lines[start]);
        if (headers.Length != columns.Length) return null;
        var rows = new List<string[]>();
        for (int i = start + 2; i < _bodyEnd && _lines[i].Contains('|'); i++)
        {
            var cells = Cells(_lines[i]);
            if (cells.Length != headers.Length) break;   // неполная строка останется видна как текст
            rows.Add(cells);
        }
        return new SummaryTable(start, headers, rows);

        static string[] Cells(string line)
        {
            var text = line.Trim();
            if (text.StartsWith('|')) text = text[1..];
            if (text.EndsWith('|') && !text.EndsWith(@"\|")) text = text[..^1];
            return Regex.Split(text, @"(?<!\\)\|").Select(c => c.Trim().Replace(@"\|", "|")).ToArray();
        }
    }

    public static SummaryDoc? Load(string folder)
    {
        var path = Path.Combine(folder, "summary.md");
        return File.Exists(path) ? new SummaryDoc(path) : null;
    }

    static TimeSpan? ParseTime(string s)
    {
        if (s.Length == 0) return null;
        if (s.Count(c => c == ':') == 1) s = "0:" + s;
        return TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var t) ? t : null;
    }

    public int TaskCount => Lines.Count(l => l is SummaryTask);

    /// <summary>Первое предложение раздела "Кратко" — тема для старых саммари без заголовка-темы.</summary>
    public string? FirstSentence()
    {
        var text = Lines.SkipWhile(l => l is not SummaryHeading { Text: "Кратко" }).Skip(1).FirstOrDefault() switch
        {
            SummaryText t => t.Text,
            SummaryBullet b => b.Text,
            _ => null,
        };
        if (text == null) return null;
        int dot = text.IndexOfAny(['.', '!', '?']);
        return dot > 0 ? text[..dot] : text;
    }

    /// <summary>Галочка у задачи сохраняется прямо в summary.md.</summary>
    public void SetDone(SummaryTask task, bool done)
    {
        _lines[task.LineIndex] = Regex.Replace(_lines[task.LineIndex], @"\[( |x|X)\]", done ? "[x]" : "[ ]", RegexOptions.None, TimeSpan.FromSeconds(1));
        File.WriteAllLines(_path, _lines);
    }

    /// <summary>Текст для буфера обмена: Markdown без подписи модели.</summary>
    public string ToClipboard() => string.Join(Environment.NewLine, _lines, 0, _bodyEnd).Trim();
}

public enum CallState { Recording, Processing, Done, NotProcessed, Failed }

/// <summary>Папка одного звонка: "yyyy-MM-dd HH-mm-ss Приложение".</summary>
public sealed class CallRecord : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Перерисовать строку в списке: состояние, ход обработки или название изменились.</summary>
    public void Notify() => PropertyChanged?.Invoke(this, new(""));

    const string MetaFile = "meta.json";

    public required string Folder { get; init; }
    public required DateTime StartedAt { get; init; }
    public required string App { get; init; }
    public TimeSpan Duration { get; init; }
    public string Title { get; set; } = "";
    public int TaskCount { get; init; }
    public int ShotCount { get; init; }
    public bool HasVideo { get; init; }
    public string? Error { get; init; }
    public CallState State { get; set; }
    /// <summary>Ход обработки для звонка в состоянии Processing.</summary>
    public string Progress { get; set; } = "";

    public bool HasError => Error != null && State is CallState.Done or CallState.Failed;

    /// <summary>Пока звонок пишется или обрабатывается, плеер не открываем: файлы заняты, а после распознавания wav сжимается.</summary>
    public bool HasAudio => State is not (CallState.Recording or CallState.Processing) && Duration > TimeSpan.Zero;

    public string DayLabel
    {
        get
        {
            var d = StartedAt.Date;
            if (d == DateTime.Today) return "Сегодня";
            if (d == DateTime.Today.AddDays(-1)) return "Вчера";
            var culture = CultureInfo.GetCultureInfo("ru-RU");
            return d.Year == DateTime.Today.Year ? d.ToString("d MMMM, dddd", culture) : d.ToString("d MMMM yyyy", culture);
        }
    }

    public string Heading => $"{App} · {StartedAt:HH:mm}";
    public string AccessibleName => $"{Heading}. {Title}";

    public string Meta => State switch
    {
        CallState.Recording => "Идёт запись",
        CallState.Processing => string.IsNullOrEmpty(Progress) ? "Обработка…" : Progress,
        CallState.Failed => "Не удалось обработать",
        CallState.NotProcessed => $"{FormatDuration(Duration)} · не обработан",
        _ when Error != null => $"{FormatDuration(Duration)} · саммари не получилось",
        _ => FormatDuration(Duration) + (HasVideo ? " · видео" : "") + (TaskCount > 0 ? $" · задач: {TaskCount}" : "") + (ShotCount > 0 ? $" · снимков: {ShotCount}" : ""),
    };

    public static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} ч {t.Minutes:D2} мин" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} мин" : $"{t.Seconds} с";

    /// <summary>Название, заданное вручную ("Переименовать").</summary>
    public void Rename(string title)
    {
        Title = title;
        var path = Path.Combine(Folder, MetaFile);
        if (string.IsNullOrWhiteSpace(title)) File.Delete(path);
        else File.WriteAllText(path, JsonSerializer.Serialize(new MetaJson(title)));
    }

    record MetaJson(string Title);

    static readonly Regex FolderName = new(@"^(\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}) (.+)$", RegexOptions.Compiled);

    public static CallRecord? Load(string folder)
    {
        var m = FolderName.Match(Path.GetFileName(folder));
        if (!m.Success || Tracks.Find(folder, Tracks.Mic) == null) return null;
        var started = DateTime.ParseExact(m.Groups[1].Value, "yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        var app = m.Groups[2].Value;

        var summary = SummaryDoc.Load(folder);
        string? custom = null;
        try
        {
            var meta = Path.Combine(folder, MetaFile);
            if (File.Exists(meta)) custom = JsonSerializer.Deserialize<MetaJson>(File.ReadAllText(meta))?.Title;
        }
        catch { }
        var errorPath = Path.Combine(folder, CallProcessor.ErrorFile);
        var error = File.Exists(errorPath) ? File.ReadAllText(errorPath).Trim() : null;
        bool transcribed = File.Exists(Path.Combine(folder, "transcript.md"));

        // Заголовок summary.md у старых саммари — просто имя папки, а не тема.
        var title = custom
            ?? (summary?.Title is { } t && t != Path.GetFileName(folder) ? t : null)
            ?? summary?.FirstSentence()
            ?? (app == "Вручную" ? "Запись вручную" : $"Звонок в {app}");

        return new CallRecord
        {
            Folder = folder,
            StartedAt = started,
            App = app,
            Duration = Tracks.Duration(folder, Tracks.System),
            Title = title,
            TaskCount = summary?.TaskCount ?? 0,
            ShotCount = Screenshots.Count(folder),
            HasVideo = Videos.List(folder).Count > 0,
            Error = error,
            // Транскрипт есть, а саммари упало — звонок всё равно можно читать и слушать.
            State = transcribed ? CallState.Done : error != null ? CallState.Failed : CallState.NotProcessed,
        };
    }

    public static List<CallRecord> LoadAll(string root)
    {
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root)
            .Select(Load)
            .OfType<CallRecord>()
            .OrderByDescending(c => c.StartedAt)
            .ToList();
    }

    /// <summary>Поиск по названию, саммари и транскрипту (файлы читаются только при поиске).</summary>
    public bool Matches(string query)
    {
        if (Title.Contains(query, StringComparison.OrdinalIgnoreCase) || App.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var name in new[] { "summary.md", "transcript.md" })
        {
            var path = Path.Combine(Folder, name);
            try { if (File.Exists(path) && File.ReadAllText(path).Contains(query, StringComparison.OrdinalIgnoreCase)) return true; }
            catch { }
        }
        return false;
    }
}
