namespace RecordSummary;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Проверка детектора без трея: RecordSummary.exe --detect — кто сейчас держит микрофон (в лог).
        if (args.Length == 1 && args[0] == "--detect")
            return Detect();
        // Проверка записи без детектора: RecordSummary.exe --record 10 [папка]
        if (args.Length >= 2 && args[0] == "--record")
            return Record(int.Parse(args[1]), args.ElementAtOrDefault(2));
        // Проверка видео без звонка: RecordSummary.exe --video 10 папка [путь к exe, чьё окно снимать]
        if (args.Length >= 3 && args[0] == "--video")
            return Video(int.Parse(args[1]), args[2], args.ElementAtOrDefault(3));
        // Транскрипт и саммари готовой записи: RecordSummary.exe --process "папка звонка"
        if (args.Length == 2 && args[0] == "--process")
            return Process(args[1], false).GetAwaiter().GetResult();
        // Только саммари по готовому транскрипту: RecordSummary.exe --summary "папка звонка"
        if (args.Length == 2 && args[0] == "--summary")
            return Process(args[1], true).GetAwaiter().GetResult();

        bool background = args is ["--background"];
        using var mutex = new Mutex(true, @"Local\RecordSummary.SingleInstance" + TrayApp.InstanceSuffix, out bool first);
        if (!first)
        {
            // Уже запущено: повторный запуск открывает окно записей работающего экземпляра.
            if (!background)
            {
                try { using var show = EventWaitHandle.OpenExisting(TrayApp.ShowWindowEvent); show.Set(); } catch { }
            }
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp(showOnStart: args is ["--show"]));
        return 0;
    }

    static int Detect()
    {
        var cfg = Config.Load();
        var users = MicUsers.Active();
        Log.Write(users.Count == 0 ? "Микрофон никто не держит" : "Микрофон держат: " + string.Join("; ", users));
        Log.Write($"Звонок: {CallDetector.FindCallApp(cfg) ?? "нет"}");
        return 0;
    }

    static async Task<int> Process(string folder, bool summaryOnly)
    {
        try
        {
            var result = await CallProcessor.ProcessAsync(folder, Config.Load(), new Progress<string>(Log.Write), summaryOnly);
            Log.Write($"Готово: {result}");
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"Ошибка обработки: {e}");
            return 1;
        }
    }

    static int Video(int seconds, string folder, string? exe)
    {
        var cfg = Config.Load();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var video = new VideoRecorder(folder, () => clock.Elapsed);
        video.Failed += e => Log.Write($"Видео упало: {e}");
        video.Start(cfg, exe);
        Thread.Sleep(seconds * 1000);
        video.Stop();
        // Кодировщик дописывает файл в фоне — ждём, пока появится готовый фрагмент.
        for (int i = 0; i < 100 && Videos.List(folder).Count == 0; i++) Thread.Sleep(100);
        foreach (var v in Videos.List(folder))
            Log.Write($"{Path.GetFileName(v.Path)}: {v.Start}–{v.End}, {new FileInfo(v.Path).Length / 1024} КБ");
        return 0;
    }

    static int Record(int seconds, string? folder)
    {
        folder ??= Path.Combine(Config.Load().OutputPath, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} test");
        using (new CallRecorder(folder, Config.Load().CallApps.Keys))
            Thread.Sleep(seconds * 1000);
        foreach (var f in Directory.GetFiles(folder, "*.wav"))
        {
            using var r = new NAudio.Wave.WaveFileReader(f);
            Log.Write($"{Path.GetFileName(f)}: {r.TotalTime.TotalSeconds:F2} с, {r.WaveFormat}");
        }
        return 0;
    }
}
