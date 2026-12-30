using System.Diagnostics;

namespace Launcher.Core;

public sealed record ClancyDisplayOptions(string Console, bool Native, string? Resolution, string? DisplayMode, string? Upscaler);

public sealed record SessionResult(int ExitCode, string? LocalBackup, int DriveCopies, string? BackupError, string? DriveError)
{
    public string? HistoryError { get; init; }
    public string? Failure { get; init; }

    public string Summary => string.Join(" · ", new[]
    {
        ExitCode == 0 ? "Sessão encerrada" : Failure is null ?
            $"Clancy encerrou com código {ExitCode}. Consulte os logs." : $"O jogo não abriu (código {ExitCode}): {Failure}",
        HistoryError is null ? null : $"Histórico: {HistoryError}",
        BackupError is not null ? $"Falha no backup: {BackupError}" :
            LocalBackup is null ? "Sem arquivos de save para copiar" : "Backup local verificado",
        DriveError is not null ? $"Drive: {DriveError}" :
            DriveCopies > 0 ? "Cópias no destino do Drive verificadas no PC. Confirme o upload no Drive web." : null
    }.OfType<string>());
}

public sealed class Clancy(Store store)
{
    public const string LauncherName = "Clancy Launcher.exe";
    public const string RuntimeName = "clancy.exe";
    public const string MissingRuntimeMessage = "O runtime do Clancy está ausente. Abra o Clancy Launcher, confira o Status na aba Jogo e, se necessário, extraia o pacote completo.";

    public static bool IsInstallSelection(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path) &&
        (IsNamed(path, LauncherName) || IsNamed(path, RuntimeName));

    public static string? FindRuntime(string selection)
    {
        if (!IsInstallSelection(selection))
            return null;
        var path = Path.GetFullPath(selection);
        if (IsNamed(path, RuntimeName))
            return path;
        var root = PackageRoot(path);
        var runtime = Path.Combine(root, "bin", RuntimeName);
        if (File.Exists(runtime))
            return runtime;
        runtime = Path.Combine(root, RuntimeName);
        return File.Exists(runtime) ? runtime : null;
    }

    /// <summary>A versão instalada, do arquivo VERSION que acompanha o Clancy.</summary>
    public static string? ReadVersion(string? selection)
    {
        if (!IsInstallSelection(selection))
            return null;
        try
        {
            var version = File.ReadLines(Path.Combine(PackageRoot(selection!), "VERSION")).FirstOrDefault()?.Trim();
            return version is { Length: > 0 and <= 32 } ? version : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static string DisplayName(string? selection) =>
        ReadVersion(selection) is { } version ? $"Clancy {version}" : "Clancy";

    /// <summary>Muda quando o Clancy é atualizado ou quando suas opções são salvas.</summary>
    public static string? InstallState(string selection) => FindRuntime(selection) is not { } runtime ? null :
        $"{runtime}|{ReadVersion(selection)}|{File.GetLastWriteTimeUtc(Path.Combine(PackageRoot(selection), "launcher.ini")).Ticks}";

    public static ClancyDisplayOptions? ReadDisplayOptions(string selection)
    {
        if (string.IsNullOrWhiteSpace(selection))
            return null;
        var runtime = RequireRuntime(selection);
        return ClancyPreview.Read(runtime, PackageRoot(selection))?.DisplayOptions;
    }

    public static string PackageRoot(string executable)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(executable))!;
        return IsNamed(executable, RuntimeName) && IsNamed(folder, "bin") ? Path.GetDirectoryName(folder)! : folder;
    }

    public FileStream Acquire()
    {
        var directory = store.LocalRoot;
        Store.RejectLinks(directory);
        Directory.CreateDirectory(directory);
        FileStream lease;
        try { lease = File.Open(Path.Combine(directory, "operation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("O launcher já está executando o jogo ou gerenciando dados.", ex); }
        try
        {
            foreach (var name in new[] { "clancy", "clancy-game", "game_scarlett_master" })
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var process in processes)
                    process.Dispose();
                if (processes.Length > 0)
                    throw new IOException("Feche o jogo e os processos clancy.exe e clancy-game.exe antes de continuar.");
            }
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    public ProcessStartInfo StartInfo(Settings settings, Player player)
        => InstalledSession(settings, player).Item1;

    private ProcessStartInfo StartInfo(Settings settings, Player player, string runtime, string root, ClancyPreview? preview)
    {
        ValidateExecutable(settings.Game, "game_scarlett_master.exe");
        var data = store.ProfileData(settings, player);
        if (!Path.IsPathFullyQualified(settings.Cache))
            throw new InvalidDataException("Selecione a pasta do Clancy em Configurações para localizar o cache.");
        var cache = Path.GetFullPath(settings.Cache);
        Store.RejectLinks(data);
        Store.RejectLinks(cache);
        var gameFolder = Path.GetDirectoryName(settings.Game)!;
        if (Store.Overlap(data, cache) || Store.Overlap(data, gameFolder) || Store.Overlap(cache, gameFolder) ||
            settings.Players.Any(p => p.Id != player.Id && Store.Overlap(data, store.ProfileData(settings, p))))
            throw new InvalidDataException("As pastas de saves, jogo, cache e perfis devem ser independentes.");

        var info = new ProcessStartInfo(runtime)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "run", settings.Game, "--execute", "--console", settings.Console })
            info.ArgumentList.Add(arg);
        foreach (var key in info.Environment.Keys.Where(key => key.StartsWith("CLANCY_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        info.Environment["CLANCY_GAME_DIR"] = gameFolder;
        info.Environment["CLANCY_DATA_DIR"] = data;
        info.Environment["CLANCY_CACHE_DIR"] = cache;
        info.Environment["CLANCY_DISPLAY_SIZE"] = "host";
        if (preview is not null)
            preview.Apply(info, SourceTitle(settings), IsOriginal(player));
        Displays.Apply(info.Environment, settings, Displays.List);
        if (preview?.DisplayOptions.Native == true)
        {
            var version = ReadVersion(settings.Clancy);
            Performance.Apply(info.Environment, settings, version);
            NativeEngine.RequireReady(info.FileName, settings.Game, version);
        }
        return info;
    }

    public async Task<SessionResult> RunAsync(Guid playerId)
    {
        using var lease = Acquire();
        var settings = store.Load();
        var player = settings.Players.SingleOrDefault(p => p.Id == playerId)
            ?? throw new InvalidOperationException("O perfil deste atalho não existe. Crie o atalho novamente no launcher.");
        var (info, preview) = InstalledSession(settings, player);
        var data = info.Environment["CLANCY_DATA_DIR"]!;
        if (player.UseExistingData && player.RestoredVersion is null &&
            !Directory.Exists(Path.Combine(data, Store.TitleId, "saves")))
            throw new IOException("A pasta original de saves está indisponível. Confira o caminho antes de iniciar o jogo.");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(info.Environment["CLANCY_CACHE_DIR"]!);
        var backups = new Snapshots(store);
        backups.Create(settings, player);
        if (!IsOriginal(player))
            preview?.PrepareProfile(SourceTitle(settings), Path.Combine(data, Store.TitleId));

        Store.RejectLinks(store.Logs);
        Directory.CreateDirectory(store.Logs);
        var log = Path.Combine(store.Logs, $"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{player.Id:N}");
        using var output = File.Open(log + ".out.log", FileMode.CreateNew);
        using var errors = File.Open(log + ".err.log", FileMode.CreateNew);
        using var process = Process.Start(info) ?? throw new IOException("Falha ao iniciar o Clancy.");
        var startedAt = DateTimeOffset.UtcNow;
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(output);
        var stderr = process.StandardError.BaseStream.CopyToAsync(errors);
        var gameExit = preview?.DisplayOptions.Native == true
            ? NativeEngine.WaitForExitAsync(process, info.FileName) : ExitCodeAsync(process);
        using var stopPresence = new CancellationTokenSource();
        var presence = settings.DiscordPresence ? DiscordPresence.RunAsync(startedAt, stopPresence.Token) : Task.CompletedTask;
        PlaySession? session;
        try { session = await TrackPlayAsync(process, gameExit); }
        finally
        {
            await stopPresence.CancelAsync();
            await presence;
        }
        string? historyError = null;
        if (session is not null)
        {
            try { new PlayHistory(store).Record(player.Id, session); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                historyError = ex.Message;
            }
        }

        string? backup = null;
        string? backupError = null;
        string? driveError = null;
        var copies = 0;
        try { backup = backups.Create(settings, player); }
        catch (Exception ex) { backupError = ex.Message; }
        try { copies = backups.Export(settings, player); }
        catch (Exception ex) { driveError = ex.Message; }
        await Task.WhenAll(stdout, stderr);
        var exitCode = await gameExit;
        await errors.DisposeAsync();
        return new(exitCode, backup, copies, backupError, driveError)
        {
            HistoryError = historyError,
            Failure = exitCode != 0 ? NativeEngine.FailureIn(log + ".err.log") : null
        };
    }

    private static async Task<int> ExitCodeAsync(Process process)
    {
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private static async Task<PlaySession?> TrackPlayAsync(Process process, Task gameExit)
    {
        // Clancy runs the title inside its own process. The visible window separates play from early startup failures.
        while (!gameExit.IsCompleted)
        {
            process.Refresh();
            if (process.MainWindowHandle != IntPtr.Zero)
            {
                var startedAt = DateTimeOffset.UtcNow;
                var timer = Stopwatch.StartNew();
                await gameExit;
                return new(startedAt, timer.Elapsed);
            }
            await Task.WhenAny(gameExit, Task.Delay(250));
        }
        await gameExit;
        return null;
    }

    private (ProcessStartInfo, ClancyPreview?) InstalledSession(Settings settings, Player player)
    {
        var runtime = RequireRuntime(settings.Clancy);
        var root = PackageRoot(settings.Clancy);
        var preview = ClancyPreview.Read(runtime, root);
        return (StartInfo(settings, player, runtime, root, preview), preview);
    }

    private static string RequireRuntime(string selection)
    {
        if (FindRuntime(selection) is { } runtime)
            return runtime;
        throw new FileNotFoundException(IsInstallSelection(selection) ? MissingRuntimeMessage :
            "Selecione a pasta do Clancy em Configurações.");
    }

    private static bool IsNamed(string path, string name) =>
        string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase);

    private static string SourceTitle(Settings settings) => Path.Combine(
        Path.IsPathFullyQualified(settings.ExistingData) ? settings.ExistingData : Path.Combine(PackageRoot(settings.Clancy), "data"),
        Store.TitleId);

    private static bool IsOriginal(Player player) => player.UseExistingData && player.RestoredVersion is null;

    private static void ValidateExecutable(string path, string name)
    {
        if (!Path.IsPathFullyQualified(path) || !IsNamed(path, name) ||
            !File.Exists(path))
            throw new FileNotFoundException($"Selecione um arquivo válido: {name}.");
    }
}
