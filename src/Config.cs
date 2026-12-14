using System.Text.Encodings.Web;
using System.Text.Json;

namespace RecordSummary;

public sealed class Config
{
    public static readonly string BaseDir = AppContext.BaseDirectory;
    static readonly string FilePath = Path.Combine(BaseDir, "config.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>true — начинать запись сразу; false — спрашивать уведомлением.</summary>
    public bool AutoRecord { get; set; }

    /// <summary>Плашка поверх окон: "Записать?" при звонке и таймер с кнопками во время записи.</summary>
    public bool ShowRecordingWidget { get; set; } = true;

    /// <summary>Где пользователь оставил плашку; null — правый нижний угол.</summary>
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }

    /// <summary>Видео экрана: "off" — нет кнопки, "button" — по кнопке в плашке, "always" — вместе с каждой записью.</summary>
    public string VideoMode { get; set; } = "button";

    /// <summary>"window" — окно приложения звонка (если не нашлось — монитор), "screen" — монитор с окном в фокусе.</summary>
    public string VideoSource { get; set; } = "window";

    public int VideoFramerate { get; set; } = 15;

    /// <summary>Больше — уменьшается до этой высоты: 1080p читаемо и вдвое легче 4K.</summary>
    public int VideoMaxHeight { get; set; } = 1080;

    /// <summary>Сколько приложение должно держать микрофон, чтобы считать это звонком (отсекает голосовой поиск и т.п.).</summary>
    public int StartDelaySeconds { get; set; } = 3;

    /// <summary>Сколько микрофон должен быть свободен, чтобы считать звонок законченным.</summary>
    public int StopDelaySeconds { get; set; } = 5;

    public int PollMs { get; set; } = 1000;

    /// <summary>После распознавания сжимать дорожки в MP3: час звонка ~60 МБ вместо ~4 ГБ wav.</summary>
    public bool CompressAudio { get; set; } = true;

    /// <summary>Папка для записей; пусто — Документы\RecordSummary.</summary>
    public string OutputDir { get; set; } = "";

    /// <summary>
    /// Фрагмент имени exe или пакета → название для уведомлений.
    /// Обычные программы видны по пути к exe, UWP/MSIX (новый Teams, WhatsApp) — по имени пакета.
    /// </summary>
    public Dictionary<string, string> CallApps { get; set; } = new()
    {
        ["zoom.exe"] = "Zoom",
        ["ms-teams.exe"] = "Teams",
        ["MSTeams_"] = "Teams",
        ["teams.exe"] = "Teams",
        ["telegram.exe"] = "Telegram",
        ["discord.exe"] = "Discord",
        ["slack.exe"] = "Slack",
        ["WhatsApp"] = "WhatsApp",
        ["skype"] = "Skype",
        ["chrome.exe"] = "Chrome",
        ["msedge.exe"] = "Edge",
        ["firefox.exe"] = "Firefox",
        ["Yandex\\YandexBrowser"] = "Яндекс Браузер",
        ["YandexTelemost"] = "Телемост",
    };

    /// <summary>
    /// Приложения из списка по умолчанию, которые уже попали в CallApps этого файла. Новые при обновлении
    /// дописываются в CallApps, а удалённые пользователем в настройках не возвращаются.
    /// </summary>
    public List<string>? KnownCallApps { get; set; }

    /// <summary>Добавлены в список по умолчанию после появления KnownCallApps — их в старом config.json ещё нет.</summary>
    static readonly string[] AddedCallApps = ["YandexTelemost"];

    void AddNewCallApps()
    {
        var defaults = new Config().CallApps;
        KnownCallApps ??= defaults.Keys.Except(AddedCallApps).ToList();
        foreach (var (pattern, name) in defaults)
            if (!KnownCallApps.Contains(pattern))
            {
                CallApps.TryAdd(pattern, name);
                KnownCallApps.Add(pattern);
            }
    }

    // --- Транскрипция (whisper.cpp) ---

    /// <summary>Путь к ggml-модели whisper. Относительный путь ищется рядом с exe и выше по дереву папок.</summary>
    public string WhisperModel { get; set; } = "models/ggml-large-v3-turbo-q5_0.bin";

    /// <summary>Код языка ("ru", "en", ...) или "auto".</summary>
    public string Language { get; set; } = "ru";

    public bool UseGpu { get; set; } = true;

    /// <summary>Номер Vulkan-устройства (если видеокарт несколько, например встроенная + дискретная).</summary>
    public int GpuDevice { get; set; } = 0;

    /// <summary>Разделять собеседников по голосу: "Собеседник 1", "Собеседник 2"… вместо одного "Собеседника".</summary>
    public bool SplitSpeakers { get; set; } = true;

    /// <summary>Сколько собеседников (без вас), если известно заранее; 0 — определить по голосам.</summary>
    public int SpeakerCount { get; set; } = 0;

    /// <summary>Порог похожести голосов при автоопределении: больше — меньше собеседников (меньше дробит одного на двоих). 0,5 у sherpa по умолчанию делит одного человека на нескольких.</summary>
    public float SpeakerThreshold { get; set; } = 0.75f;

    // --- Саммари ---

    /// <summary>"local" — gguf-модель внутри приложения, "api" — OpenAI-совместимый API, "off" — только транскрипт.</summary>
    public string SummaryProvider { get; set; } = "local";

    public PromptLibrary Prompts { get; set; } = new();

    // Единственный промт из старого config.json переносим в библиотеку при первом запуске.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SummaryPrompt { get; set; }

    public string LocalModel { get; set; } = "models/Qwen2.5-7B-Instruct-Q4_K_M.gguf";

    /// <summary>Откуда скачать локальную модель, если её нет. Пусто — не скачивать.</summary>
    public string LocalModelUrl { get; set; } = "https://huggingface.co/bartowski/Qwen2.5-7B-Instruct-GGUF/resolve/main/Qwen2.5-7B-Instruct-Q4_K_M.gguf";

    /// <summary>Контекст локальной модели в токенах. Длинный звонок режется на куски под него.</summary>
    public int LocalContextSize { get; set; } = 16384;

    /// <summary>Сколько слоёв держать на видеокарте (99 = все). Уменьшите, если не хватает видеопамяти.</summary>
    public int LocalGpuLayers { get; set; } = 99;

    /// <summary>Базовый адрес OpenAI-совместимого API.</summary>
    public string ApiBaseUrl { get; set; } = "https://openrouter.ai/api/v1";

    /// <summary>Ключ API; пусто — для OpenRouter и RouterAI берётся из переменной окружения сервиса.</summary>
    public string ApiKey { get; set; } = "";

    public string ApiModel { get; set; } = "anthropic/claude-sonnet-5.5";

    /// <summary>Сколько символов транскрипта отправлять в API за раз; длиннее — режется на куски.</summary>
    public int ApiMaxInputChars { get; set; } = 400_000;

    /// <summary>Лимит токенов для итогового саммари через API. Заметки по фрагментам запрашиваются отдельно.</summary>
    public int ApiMaxOutputTokens { get; set; } = 16_384;

    public string OutputPath => string.IsNullOrWhiteSpace(OutputDir)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RecordSummary")
        : OutputDir;

    public static Config Load()
    {
        Config cfg;
        try
        {
            cfg = File.Exists(FilePath) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath), Json) ?? new() : new();
        }
        catch (Exception e)
        {
            Log.Write($"config.json не прочитан, настройки по умолчанию: {e.Message}");
            return new();
        }
        cfg.AddNewCallApps();
        cfg.Prompts ??= new();
        cfg.Prompts.ImportLegacy(cfg.SummaryPrompt);
        cfg.SummaryPrompt = null;
        cfg.Save();   // чтобы в файле появились новые настройки
        return cfg;
    }

    public void Save()
    {
        // Записываем новый файл целиком до замены, чтобы при сбое не потерять старые настройки и промт.
        var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) { Log.Write($"config.json не сохранён: {e.Message}"); }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Находит файл модели: абсолютный путь, рядом с exe, или в родительских папках (удобно при запуске из bin/).</summary>
    public static string? Resolve(string model)
    {
        if (Path.IsPathRooted(model)) return File.Exists(model) ? model : null;
        for (var dir = new DirectoryInfo(BaseDir); dir != null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, model);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public Config Clone() => JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(this, Json), Json)!;

    /// <summary>Модели в папках models/ рядом с exe и выше по дереву, в виде "models/имя" (так их находит Resolve).</summary>
    public static IEnumerable<(string Value, string File)> FindModels(string pattern)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var dir = new DirectoryInfo(BaseDir); dir != null; dir = dir.Parent)
        {
            var models = new DirectoryInfo(Path.Combine(dir.FullName, "models"));
            if (!models.Exists) continue;
            foreach (var f in models.EnumerateFiles(pattern).OrderBy(f => f.Name))
                if (seen.Add(f.Name)) yield return ("models/" + f.Name, f.FullName);
        }
    }

    public static string DefaultPath(string model) => Path.IsPathRooted(model) ? model : Path.Combine(BaseDir, model);

    /// <summary>Скачивает файл через .part, чтобы оборванная загрузка не выглядела готовой моделью.</summary>
    public static async Task DownloadAsync(Func<Task<Stream>> open, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".part";
        await using (var src = await open())
        await using (var dst = File.Create(tmp))
            await src.CopyToAsync(dst);
        File.Move(tmp, path, true);
    }
}

public static class Log
{
    static readonly object Gate = new();
    public static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "recordsummary.log");

    public static void Write(string msg)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
        lock (Gate)
        {
            try { File.AppendAllText(FilePath, line + Environment.NewLine); } catch { }
        }
        Console.WriteLine(line);
    }
}
