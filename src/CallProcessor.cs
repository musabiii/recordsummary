using System.Diagnostics;

namespace RecordSummary;

/// <summary>
/// Папка звонка (mic.wav + system.wav) → transcript.md + transcript.json → summary.md.
/// Модели грузятся на время обработки и сразу освобождаются: whisper и LLM вместе не держат видеопамять.
/// Если обработка упала, в папке остаётся error.txt — по нему окно записей показывает ошибку.
/// </summary>
public static class CallProcessor
{
    public const string ErrorFile = "error.txt";

    static readonly SemaphoreSlim Queue = new(1, 1);   // два звонка подряд обрабатываются по очереди

    /// <summary>Путь к summary.md, или к transcript.md, если саммари выключено или не получилось.</summary>
    /// <param name="summaryOnly">Транскрипт устраивает — только заново сделать саммари по нему (например, после смены промта или модели).</param>
    public static Task<string> ProcessAsync(string folder, Config cfg, IProgress<string> status, bool summaryOnly = false,
        CancellationToken ct = default, PromptChoice? choice = null) =>
        ProcessAsync(folder, () => cfg, status, summaryOnly, ct, choice);

    internal static async Task<string> ProcessAsync(string folder, Func<Config> currentConfig, IProgress<string> status, bool summaryOnly = false,
        CancellationToken ct = default, PromptChoice? choice = null)
    {
        await Queue.WaitAsync(ct);
        var errorPath = Path.Combine(folder, ErrorFile);
        try
        {
            File.Delete(errorPath);
            return summaryOnly
                ? await ResummarizeAsync(folder, currentConfig(), status, ct, choice)
                : await RunAsync(folder, currentConfig, status, ct);
        }
        catch (Exception e)
        {
            try { await File.WriteAllTextAsync(errorPath, e.Message, CancellationToken.None); } catch { }
            throw;
        }
        finally { Queue.Release(); }
    }

    static async Task<string> RunAsync(string folder, Func<Config> currentConfig, IProgress<string> status, CancellationToken ct)
    {
        var cfg = currentConfig();
        var sw = Stopwatch.StartNew();
        var title = Path.GetFileName(folder.TrimEnd('\\', '/'));
        var transcriptPath = Path.Combine(folder, "transcript.md");

        var micAudio = await Task.Run(() => Transcriber.ReadAudio(Tracks.Require(folder, Tracks.Mic)), ct);
        var systemAudio = await Task.Run(() => Transcriber.ReadAudio(Tracks.Require(folder, Tracks.System)), ct);
        // До whisper: разделение на CPU, видеопамять ему не нужна.
        var speakers = cfg.SplitSpeakers ? await Diarizer.RunAsync(systemAudio, cfg, status, ct) : null;

        List<Utterance> dialog;
        using (var t = await Transcriber.CreateAsync(cfg, status))
        {
            var mic = await t.TranscribeAsync(micAudio, Tracks.Mic, Transcript.Me, null, status, ct);
            var system = await t.TranscribeAsync(systemAudio, Tracks.System, Transcript.Them, speakers, status, ct);
            dialog = Transcript.Merge(mic, Transcript.Renumber(system));
        }
        await File.WriteAllTextAsync(transcriptPath, Transcript.ToMarkdown(title, dialog), ct);
        await Transcript.SaveJsonAsync(Path.Combine(folder, Transcript.JsonFile), dialog, ct);
        Log.Write($"Транскрипт готов за {sw.Elapsed.TotalSeconds:F0} с: {dialog.Count} реплик");

        // Сжимаем сразу после распознавания: даже если саммари не получится, место уже освобождено.
        if (cfg.CompressAudio) CompressQuietly(folder, status);

        if (dialog.Count == 0) return transcriptPath;
        // Пока шло распознавание, пользователь мог применить новый промт или сменить модель.
        return await SummarizeAsync(folder, title, dialog, currentConfig(), status, ct) ?? transcriptPath;
    }

    static async Task<string> ResummarizeAsync(string folder, Config cfg, IProgress<string> status, CancellationToken ct, PromptChoice? choice)
    {
        var dialog = Transcript.Load(folder);
        if (dialog.Count == 0) throw new InvalidOperationException("Транскрипта нет или он пустой — звонок нужно распознать заново");
        var title = Path.GetFileName(folder.TrimEnd('\\', '/'));
        return await SummarizeAsync(folder, title, dialog, cfg, status, ct, choice)
            ?? throw new InvalidOperationException("Саммари выключено в настройках");
    }

    /// <summary>Путь к summary.md; null — саммари выключено.</summary>
    static async Task<string?> SummarizeAsync(string folder, string title, List<Utterance> dialog, Config cfg,
        IProgress<string> status, CancellationToken ct, PromptChoice? choice = null)
    {
        using var llm = await Summarizer.CreateAsync(cfg, status);
        if (llm == null) return null;

        var sw = Stopwatch.StartNew();
        choice ??= cfg.Prompts.Default();
        var summary = await Summarizer.SummarizeAsync(llm, Transcript.Format(dialog), choice.Text, status, ct);
        // Тему модель пишет первой строкой "# …"; если забыла — заголовок по папке.
        if (!summary.StartsWith("# ")) summary = $"# {title}\n\n{summary}";
        var summaryPath = Path.Combine(folder, "summary.md");
        var expense = llm is ApiLlm api && api.Expenses.Count > 0
            ? $"*{ApiExpenses.SummaryPrefix}{ApiExpenses.Describe(api.Expenses)}*\n"
            : "";
        var purpose = $"*{SummaryDoc.PurposePrefix}{choice.Purpose} · {choice.Name}*\n";
        var notice = llm is ApiLlm { LastResponseTruncated: true } ? $"*{SummaryDoc.TruncatedNotice}*\n" : "";
        await File.WriteAllTextAsync(summaryPath,
            $"{summary}\n\n---\n*Саммари: {llm.Name}. Полный текст — [transcript.md](transcript.md).*\n{purpose}{expense}{notice}", ct);
        Log.Write($"Саммари готово за {sw.Elapsed.TotalSeconds:F0} с ({llm.Name})");
        return summaryPath;
    }

    /// <summary>Сжатие не должно ронять обработку: не вышло — остаётся wav, звонок всё равно доступен.</summary>
    static void CompressQuietly(string folder, IProgress<string> status)
    {
        if (Tracks.WavBytes(folder) == 0) return;
        status.Report("Сжимаю запись…");
        var sw = Stopwatch.StartNew();
        try
        {
            long saved = Compressor.Compress(folder);
            Log.Write($"Запись сжата за {sw.Elapsed.TotalSeconds:F1} с, освобождено {saved / 1048576.0:F0} МБ");
        }
        catch (Exception e) { Log.Write($"Не удалось сжать {folder}: {e}"); }
    }

    /// <summary>
    /// Сжать записи, которые остались в wav (сделанные до включения сжатия или с выключенным).
    /// Через ту же очередь, что и обработка, чтобы не трогать звонок, который сейчас распознаётся.
    /// </summary>
    public static async Task<(int Calls, long Saved)> CompressAllAsync(IEnumerable<string> folders, IProgress<string> status, CancellationToken ct = default)
    {
        var list = folders.Where(f => Tracks.WavBytes(f) > 0).ToList();
        int done = 0;
        long saved = 0;
        foreach (var folder in list)
        {
            await Queue.WaitAsync(ct);
            try
            {
                status.Report($"Сжимаю записи: {done + 1} из {list.Count}");
                saved += await Task.Run(() => Compressor.Compress(folder), ct);
                done++;
            }
            catch (Exception e) { Log.Write($"Не удалось сжать {folder}: {e.Message}"); }
            finally { Queue.Release(); }
        }
        Log.Write($"Сжато звонков: {done} из {list.Count}, освобождено {saved / 1048576.0:F0} МБ");
        return (done, saved);
    }
}
