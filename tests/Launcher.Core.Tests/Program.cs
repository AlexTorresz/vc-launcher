using System.IO.Compression;
using System.Text.Json;
using Launcher.Core;

// O motor nativo simulado recebe tudo por variáveis e, na primeira vez, se reabre como o menu F1 faz.
if (Path.GetFileName(Environment.ProcessPath) == NativeEngine.ProgramName)
{
    var nativeData = Path.Combine(Environment.GetEnvironmentVariable("CLANCY_DATA_DIR")!, Store.TitleId, "saves");
    Directory.CreateDirectory(nativeData);
    if (Environment.GetEnvironmentVariable("CLANCY_TEST_RESTARTED") is null)
    {
        var again = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        again.Environment["CLANCY_TEST_RESTARTED"] = "1";
        System.Diagnostics.Process.Start(again);
        return;
    }
    Thread.Sleep(1500);
    File.WriteAllText(Path.Combine(nativeData, "teste-nativo"), $"{args.Length} {Environment.GetEnvironmentVariable("CLANCY_CONSOLE")}");
    Environment.Exit(3);
}

if (args.Length > 0 && args[0] == "run")
{
    var fakeData = Environment.GetEnvironmentVariable("CLANCY_DATA_DIR") ?? throw new Exception("Sem pasta de dados");
    var folder = Path.Combine(fakeData, Store.TitleId, "saves");
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, "teste-sessao"), "progresso simulado");
    Console.WriteLine("Clancy simulado finalizou");
    return;
}

if (args is ["--dry-run"])
{
    Console.WriteLine("CLANCY_DATA_DIR=synthetic-preview");
    if (File.Exists(Path.Combine(AppContext.BaseDirectory, "engine-native")))
    {
        Console.WriteLine("CLANCY_CONSOLE=series-s");
        Console.WriteLine(NativeEngine.ProgramFor(Path.Combine(AppContext.BaseDirectory, "bin", Clancy.RuntimeName)));
        return;
    }
    Console.WriteLine($"{Path.Combine(AppContext.BaseDirectory, "bin", Clancy.RuntimeName)} run synthetic --execute --console series-x");
    return;
}

if (args.Length == 2 && args[0] == "--clancy-preview")
{
    var installedStore = new Store(args[1]);
    var installed = installedStore.Load();
    var selected = installed.Players.First(p => p.UseExistingData);
    var testProfile = new Player(Guid.NewGuid(), "Verificação");
    var runner = new Clancy(installedStore);
    var actual = runner.StartInfo(installed, selected);
    var isolated = runner.StartInfo(installed, testProfile);
    Check(actual.Environment["CLANCY_DATA_DIR"] == installedStore.ProfileData(installed, selected) &&
        isolated.Environment["CLANCY_DATA_DIR"] == installedStore.ProfileData(installed, testProfile),
        "Prévia real preserva o isolamento dos saves");
    foreach (var key in new[] { "CLANCY_DISPLAY_MODE", "CLANCY_RESOLUTION", "CLANCY_FSR_PATH", "CLANCY_XESS_FG", "CLANCY_EVEN_PACING" })
    {
        Check(actual.Environment.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value) &&
            isolated.Environment[key] == value, $"{key} = {value}");
    }
    return;
}

var root = Path.Combine(Path.GetTempPath(), "gtavi-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var store = new Store(Path.Combine(root, "launcher"), Path.Combine(root, "local"));
    if (args is ["--news-probe"])
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var feed = await new RockstarNews(store).RefreshAsync(timeout.Token);
        var cachedFeed = new RockstarNews(store).ReadCache();
        Check(feed.Articles.Count == 3 && feed.Articles.All(article => article.ImageUrl is not null && article.Image is { Length: > 0 }) &&
            cachedFeed?.Articles.All(article => article.Image is { Length: > 0 }) == true,
            "Três notícias da página oficial e capas dos próprios artigos, com cache local");
        return;
    }

    var snapshots = new Snapshots(store);
    var clancy = new Clancy(store);
    var first = new Player(Guid.NewGuid(), "Ana", true);
    var second = new Player(Guid.NewGuid(), "Bia") { Avatar = 11 };
    var settings = new Settings
    {
        Players = [first, second],
        Game = Path.Combine(root, "jogo com espaços", "game_scarlett_master.exe"),
        Clancy = Path.Combine(root, "clancy", "bin", "clancy.exe"),
        Cache = Path.Combine(root, "clancy", "cache"),
        ExistingData = Path.Combine(root, "clancy", "data"),
        DriveFolder = Path.Combine(root, "Drive simulado")
    };
    foreach (var exe in new[] { settings.Clancy, settings.Game })
    {
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "simulated");
    }

    Check(store.Load().Players.Count == 0, "Config inicial");
    store.Save(settings);
    store.Save(settings);
    Check(store.Load().Players.SequenceEqual(settings.Players) &&
        File.Exists(Path.Combine(store.Home, "config", "settings.json.bak")), "JSON compartilhado e backup");
    var legacy = JsonSerializer.Deserialize<Player>("""{"Id":"a9fce54d-8509-472c-881b-cef7654ac88c","Name":"Perfil antigo"}""");
    Check(legacy?.Avatar == Player.DefaultAvatar && store.Load().Players[1].Avatar == 11,
        "Perfil antigo usa pfp-1 e escolha explícita persiste");
    Reject<InvalidDataException>(() => store.Save(settings with { Players = [first, first] }), "Perfil duplicado");
    var restoredProfile = first with { RestoredVersion = Guid.NewGuid() };
    var editStore = new Store(Path.Combine(root, "edição de perfil"), store.LocalRoot);
    var editSettings = settings with { Players = [restoredProfile, second] };
    editStore.Save(editSettings);
    editStore.UpdateProfile(first.Id, "  Anita  ", 7);
    var editedSettings = editStore.Load();
    var editedProfile = editedSettings.Players[0];
    Check(editedProfile == restoredProfile with { Name = "Anita", Avatar = 7 } &&
        editedSettings.Players[1] == second &&
        editStore.ProfileData(editedSettings, editedProfile) == editStore.ProfileData(editSettings, restoredProfile) &&
        editStore.BackupFolder(editedProfile) == editStore.BackupFolder(restoredProfile),
        "Edição de nome e foto preserva GUID, saves restaurados e backups");
    Reject<InvalidDataException>(() => editStore.UpdateProfile(first.Id, " bia ", 8), "Edição rejeita nome duplicado");
    Check(editStore.Load().Players.SequenceEqual(editedSettings.Players), "Edição inválida preserva a configuração");

    using (clancy.Acquire())
        Reject<IOException>(() => clancy.Acquire(), "Bloqueio entre launcher e atalho");

    var infoA = clancy.StartInfo(settings, first);
    var infoB = clancy.StartInfo(settings, second);
    Check(infoA.ArgumentList.SequenceEqual(new[] { "run", settings.Game, "--execute", "--console", "series-s" }) &&
        infoA.Environment["CLANCY_DATA_DIR"] != infoB.Environment["CLANCY_DATA_DIR"] &&
        infoA.Environment["CLANCY_CACHE_DIR"] == infoB.Environment["CLANCY_CACHE_DIR"], "Argumentos e isolamento");
    var partial = Path.Combine(root, "clancy sem runtime");
    Directory.CreateDirectory(partial);
    var partialLauncher = Path.Combine(partial, Clancy.LauncherName);
    File.WriteAllText(partialLauncher, "synthetic");
    Check(Clancy.IsInstallSelection(partialLauncher) && Clancy.FindRuntime(partialLauncher) is null,
        "Launcher oficial pode ser selecionado sem runtime");
    Reject<FileNotFoundException>(() => clancy.StartInfo(settings with { Clancy = partialLauncher }, second),
        "Instalação incompleta bloqueia a execução");
    var adjacentRuntime = Path.Combine(partial, Clancy.RuntimeName);
    File.WriteAllText(adjacentRuntime, "synthetic");
    Check(Clancy.FindRuntime(partialLauncher) == adjacentRuntime &&
        Clancy.FindRuntime(settings.Clancy) == settings.Clancy, "Runtime ao lado e configuração anterior permanecem válidos");
    Reject<InvalidDataException>(() => clancy.StartInfo(settings with { Cache = settings.ExistingData }, first), "Cache sobre saves");
    var previewTitle = Path.Combine(settings.ExistingData, Store.TitleId);
    Directory.CreateDirectory(previewTitle);
    File.WriteAllText(Path.Combine(previewTitle, "settings.ini"), "upscaler_mode = performance\nreflection_quality = high");
    File.WriteAllText(Path.Combine(previewTitle, "launcher_written.ini"), "settings.upscaler_mode = quality");
    var preview = ClancyPreview.Parse($"""
        {previewTitle}\settings.ini: upscaler_mode = quality
        {previewTitle}\settings.ini: upscaler = fsr
        {previewTitle}\menu_style.ini: output = 1
        CLANCY_GAME_DIR=do not use
        CLANCY_data_DIR=do not use
        CLANCY_CACHE_DIR=do not use
        CLANCY_XESS_FG=2
        CLANCY_PRELOAD=1
        {settings.Clancy} run {settings.Game} --execute --console series-x --stream-budget 3000
        """, settings.Clancy);
    preview.Apply(infoA, previewTitle, originalData: true);
    Check(infoA.Environment["CLANCY_DATA_DIR"] == settings.ExistingData &&
        !infoA.Environment.ContainsKey("CLANCY_PRELOAD") &&
        infoA.Environment["CLANCY_GAME_DIR"] == Path.GetDirectoryName(settings.Game) &&
        infoA.Environment["CLANCY_CACHE_DIR"] == settings.Cache &&
        infoA.Environment["CLANCY_XESS_FG"] == "2" && infoA.Environment["CLANCY_UPSCALER"] == "fsr" &&
        infoA.Environment["CLANCY_HDR"] == "1" && !infoA.Environment.ContainsKey("CLANCY_UPSCALER_SCALE") &&
        infoA.ArgumentList.TakeLast(3).SequenceEqual(new[] { "series-x", "--stream-budget", "3000" }),
        "Prévia oficial importa gráficos, mantém alteração F10 e protege caminhos do perfil");
    var managedTitle = Path.Combine(store.ProfileData(settings, second), Store.TitleId);
    preview.PrepareProfile(previewTitle, managedTitle);
    Check(File.ReadAllLines(Path.Combine(managedTitle, "settings.ini")).SequenceEqual(
        new[] { "upscaler_mode = performance", "reflection_quality = high", "upscaler = fsr" }) &&
        File.ReadAllText(Path.Combine(managedTitle, "menu_style.ini")).Trim() == "output = 1" &&
        !File.Exists(Path.Combine(previewTitle, "menu_style.ini")), "Opções gráficas oficiais copiadas apenas para o perfil gerenciado");
    var nativeProgram = NativeEngine.ProgramFor(settings.Clancy);
    string NativeOutput(string hdr) => $"""
        {previewTitle}\settings.ini: upscaler = fsr
        {previewTitle}\settings.ini: vsync = on
        {previewTitle}\menu_style.ini: output = {hdr}
        CLANCY_DATA_DIR=do not use
        CLANCY_DISPLAY_SIZE=host
        CLANCY_CONSOLE=series-s
        CLANCY_STREAM_BUDGET_MB=2500
        {nativeProgram}
        log: native.log
        """;
    var native = ClancyPreview.Parse(NativeOutput("1"), settings.Clancy);
    var infoNative = clancy.StartInfo(settings, first);
    native.Apply(infoNative, previewTitle, originalData: true);
    Check(native.DisplayOptions is { Native: true, Console: "series-s" } && !preview.DisplayOptions.Native &&
        infoNative.FileName == nativeProgram && infoNative.ArgumentList.Count == 0 &&
        infoNative.WorkingDirectory == Path.GetDirectoryName(nativeProgram) &&
        infoNative.Environment["CLANCY_DATA_DIR"] == settings.ExistingData &&
        infoNative.Environment["CLANCY_CONSOLE"] == "series-s" && infoNative.Environment["CLANCY_STREAM_BUDGET_MB"] == "2500" &&
        infoNative.Environment["CLANCY_HDR"] == "on", "Prévia do motor nativo abre clancy-game.exe com as opções por variáveis");
    Reject<InvalidDataException>(() => ClancyPreview.Parse(
        NativeOutput("0").Replace("CLANCY_CONSOLE=series-s", ""), settings.Clancy), "Prévia nativa sem console é recusada");
    IReadOnlyList<DisplayInfo> screens = [new(@"\\.\DISPLAY1", "", 1920, 1080, 60, true), new(@"\\.\DISPLAY2", "", 2560, 1600, 144, false)];
    var chosenDisplay = new Dictionary<string, string?> { ["CLANCY_RESOLUTION"] = "1280x720", ["CLANCY_MONITOR"] = @"\\.\DISPLAY1" };
    Displays.Apply(chosenDisplay, settings, () => screens);
    Check(chosenDisplay["CLANCY_RESOLUTION"] == "1280x720" && chosenDisplay["CLANCY_MONITOR"] == @"\\.\DISPLAY1",
        "Sem escolha no launcher, monitor e resolução seguem o Clancy");
    Displays.Apply(chosenDisplay, settings with { Monitor = @"\\.\DISPLAY2", Resolution = Displays.MonitorSize }, () => screens);
    Check(chosenDisplay["CLANCY_MONITOR"] == @"\\.\DISPLAY2" && chosenDisplay["CLANCY_RESOLUTION"] == "2560x1600",
        "Resolução do monitor acompanha o monitor escolhido");
    var infoDisplay = clancy.StartInfo(settings with { Monitor = Displays.Primary, Resolution = "1920x1080" }, second);
    Check(infoDisplay.Environment["CLANCY_MONITOR"] == "primary" && infoDisplay.Environment["CLANCY_RESOLUTION"] == "1920x1080",
        "Monitor e resolução escolhidos no launcher chegam ao Clancy");
    foreach (var invalid in new[] { settings with { Resolution = "640x480" }, settings with { Resolution = "1921x1080" },
        settings with { Monitor = @"\\.\COM1" } })
        Reject<InvalidDataException>(() => store.Save(invalid), "Monitor ou resolução inválidos são recusados");
    var tuned = new Dictionary<string, string?> { ["CLANCY_CROWD_DENSITY"] = "100%" };
    Performance.Apply(tuned, settings, "3.1.11");
    Check(tuned.Count == 1 && tuned["CLANCY_CROWD_DENSITY"] == "100%", "Sem modo de desempenho, as opções seguem o Clancy");
    Performance.Apply(tuned, settings with { Performance = Performance.Balanced }, "3.1.11");
    Check(tuned["CLANCY_CROWD_DENSITY"] == "75%" && tuned["CLANCY_TRAFFIC_DENSITY"] == "75%" && tuned["CLANCY_DRAW_DISTANCE"] == "60%" &&
        tuned["CLANCY_RRB"] == "1" && !tuned.ContainsKey("CLANCY_RAY_TRACING") && tuned["CLANCY_NATIVE_RENDER_GPU_UPLOAD"] == "1",
        "Modo equilibrado mantém o ray tracing e a gravação direta na placa");
    Performance.Apply(tuned, settings with { Performance = Performance.Maximum }, "3.1.12");
    Check(tuned["CLANCY_CROWD_DENSITY"] == "50%" && tuned["CLANCY_RAY_TRACING"] == "off" && tuned["CLANCY_NATIVE_RENDER_GPU_UPLOAD"] == "1",
        "Modo máximo desliga o ray tracing e o Clancy 3.1.12 recebe o contorno");
    Check(!tuned.ContainsKey("CLANCY_LIGHTING_PARTS"), "A iluminação fica inteira sem a opção experimental");
    Performance.Apply(tuned, settings with { Performance = Performance.Extreme }, "3.1.19");
    Check(tuned["CLANCY_CROWD_DENSITY"] == "25%" && tuned["CLANCY_TRAFFIC_DENSITY"] == "25%" && tuned["CLANCY_DRAW_DISTANCE"] == "30%" &&
        tuned["CLANCY_RAY_TRACING"] == "off", "Modo extremo reduz mais a distância, os carros e os pedestres");
    var split = new Dictionary<string, string?>();
    Performance.Apply(split, settings with { SplitLighting = true }, "3.1.19");
    Check(split.Count == 1 && split["CLANCY_LIGHTING_PARTS"] == "2", "Dividir a iluminação funciona sem modo de desempenho");
    var fixedVersion = new Dictionary<string, string?>();
    Performance.Apply(fixedVersion, settings, "3.1.13");
    Check(fixedVersion.Count == 0, "Clancy 3.1.13 sem modo de desempenho não recebe o contorno");
    var chosenUpload = new Dictionary<string, string?> { ["CLANCY_NATIVE_RENDER_GPU_UPLOAD"] = "0" };
    Performance.Apply(chosenUpload, settings, "3.1.12");
    Check(chosenUpload["CLANCY_NATIVE_RENDER_GPU_UPLOAD"] == "0", "Variável escolhida no Clancy prevalece sobre o contorno");
    Reject<InvalidDataException>(() => store.Save(settings with { Performance = "turbo" }), "Modo de desempenho inválido é recusado");
    var failedLog = Path.Combine(root, "falha.err.log");
    File.WriteAllText(failedLog, "\u001b[2m2026-12-30T16:56:37Z\u001b[0m \u001b[31mERROR\u001b[0m files: outra falha\n" +
        "\u001b[2m2026-12-30T16:56:37Z\u001b[0m \u001b[31mERROR\u001b[0m \u001b[2mclancy_native_pc::start\u001b[0m\u001b[2m:\u001b[0m the game cannot start: its mapping: GPU suspensa (0x887A0005)\n");
    Check(NativeEngine.FailureIn(failedLog) == "its mapping: GPU suspensa (0x887A0005)" && NativeEngine.FailureIn(failedLog + "x") is null &&
        new SessionResult(1, null, 0, null, null) { Failure = "motivo" }.Summary.StartsWith("O jogo não abriu (código 1): motivo"),
        "Motivo da falha ao abrir vem do log do motor nativo");
    if (OperatingSystem.IsWindows())
        Check(Displays.List() is var present && present.Count(d => d.Primary) == 1 && present.All(d => d.Width > 0 && d.Height > 0 && Displays.IsValidMonitor(d.Device)),
            "Monitores do Windows listados com tamanho e principal");
    var clancyRoot = Clancy.PackageRoot(settings.Clancy);
    var folder = ClancyFolder.Find(clancyRoot + Path.DirectorySeparatorChar);
    Check(folder == new ClancyFolder(clancyRoot, settings.Clancy, settings.ExistingData, settings.Cache) &&
        ClancyFolder.Find(Path.Combine(clancyRoot, "bin")) == folder && ClancyFolder.Find(settings.Clancy) == folder &&
        ClancyFolder.Find(root) is null && ClancyFolder.Find("clancy") is null, "Pasta raiz do Clancy localiza runtime, saves e cache");
    var ownData = Path.Combine(root, "saves movidos");
    File.WriteAllText(Path.Combine(clancyRoot, "launcher.ini"), $"; opções\r\ndata_dir = {ownData}\r\ncache_dir = \r\n");
    Check(ClancyFolder.Find(clancyRoot) is { } moved && moved.Data == ownData && moved.Cache == settings.Cache &&
        moved.Keeping(settings).Data == settings.ExistingData && moved.Keeping(settings with { Clancy = partialLauncher }).Data == ownData,
        "Pastas movidas no Clancy são respeitadas sem trocar os saves já configurados");
    File.Delete(Path.Combine(clancyRoot, "launcher.ini"));
    var nativeSource = Path.Combine(root, "origem nativa");
    var nativeTarget = Path.Combine(root, "destino nativo");
    Directory.CreateDirectory(nativeSource);
    File.WriteAllText(Path.Combine(nativeSource, "settings.ini"), "hdr = on\nsync_interval = default");
    ClancyPreview.Parse(NativeOutput("0"), settings.Clancy).PrepareProfile(nativeSource, nativeTarget);
    Check(File.ReadAllLines(Path.Combine(nativeTarget, "settings.ini")).ToHashSet().SetEquals(
        new[] { "hdr = on", "sync_interval = 1", "upscaler = fsr", "vsync = on", "display_mode = borderless" }),
        "Perfil gerenciado recebe as opções do motor nativo e mantém o HDR escolhido no jogo");
    Check(Clancy.DisplayName(settings.Clancy) == "Clancy", "Clancy sem arquivo VERSION não exibe versão");
    File.WriteAllText(Path.Combine(Clancy.PackageRoot(settings.Clancy), "VERSION"), "3.1.1\r\n");
    Check(Clancy.DisplayName(settings.Clancy) == "Clancy 3.1.1", "Versão exibida vem da instalação do Clancy");
    Check(snapshots.Create(settings, second) is null, "Perfil novo sem saves");
    var title = Path.Combine(settings.ExistingData, Store.TitleId);
    var save = Path.Combine(title, "saves", "a", "slot");
    var storage = Path.Combine(title, "storage", "b", "settings");
    Directory.CreateDirectory(Path.GetDirectoryName(save)!);
    Directory.CreateDirectory(Path.GetDirectoryName(storage)!);
    File.WriteAllText(save, "sintético");
    File.WriteAllText(storage, "configuração sintética");
    var archive = snapshots.Create(settings, first) ?? throw new Exception("Sem backup");
    Reject<IOException>(() => snapshots.Export(settings, first), "Drive indisponível preserva backup");
    Check(File.Exists(archive), "Arquivo local preservado");
    Directory.CreateDirectory(settings.DriveFolder);
    Check(snapshots.Export(settings, first) == 1 && snapshots.Export(settings, first) == 1, "Envio e reenvio idempotente");
    var exported = Directory.GetFiles(settings.DriveFolder, "*.zip", SearchOption.AllDirectories).Single();
    Snapshots.VerifyCopy(archive, exported);
    Reject<IOException>(() => snapshots.CompareDownload(settings, first, exported), "Pasta sincronizada não comprova o upload remoto");
    var downloaded = Path.Combine(root, Path.GetFileName(archive));
    File.Copy(exported, downloaded);
    var comparison = snapshots.CompareDownload(settings, first, downloaded);
    Check(comparison.Matches && comparison.LocalSha256 == Snapshots.Sha256(archive), "SHA-256 exibido para o ZIP baixado");
    File.AppendAllText(downloaded, "divergência");
    comparison = snapshots.CompareDownload(settings, first, downloaded);
    Check(!comparison.Matches && comparison.LocalSha256 != comparison.CopySha256, "Hashes distintos exibidos para um ZIP baixado divergente");
    File.AppendAllText(exported, "divergência");
    Reject<InvalidDataException>(() => snapshots.Export(settings, first), "Verificação da cópia divergente");
    Reject<InvalidDataException>(() => snapshots.Restore(settings, second, archive), "Restauração em perfil incorreto");
    File.WriteAllText(save, "nova sessão");
    Reject<InvalidDataException>(() => snapshots.Restore(settings, first, downloaded, comparison.LocalSha256),
        "ZIP alterado após a seleção não pode ser restaurado");
    Check(store.Load().Players[0] == first, "Divergência do SHA-256 mantém o perfil ativo");
    var restored = snapshots.Restore(settings, first, archive, comparison.LocalSha256);
    var restoredTitle = Path.Combine(store.ProfileData(restored, restored.Players[0]), Store.TitleId);
    Check(File.ReadAllText(Path.Combine(restoredTitle, "saves", "a", "slot")) == "sintético" &&
        File.ReadAllText(Path.Combine(restoredTitle, "storage", "b", "settings")) == "configuração sintética" &&
        File.ReadAllText(save) == "nova sessão", "Restauração validada com dados antigos preservados");

    var unsafeZip = Path.Combine(root, "unsafe.zip");
    using (var zip = ZipFile.Open(unsafeZip, ZipArchiveMode.Create))
    {
        using (var meta = zip.CreateEntry("manifest.json").Open())
            JsonSerializer.Serialize(meta, new SnapshotManifest(first.Id, new() { ["saves/../../escape"] = "bad" }));
        using var entry = zip.CreateEntry("saves/../../escape").Open();
        entry.WriteByte(42);
    }
    Reject<InvalidDataException>(() => snapshots.Restore(restored, restored.Players[0], unsafeZip), "Bloqueio de travessia no ZIP");
    Check(store.Load().Players[0] == restored.Players[0], "Falha de restauração preserva perfil ativo");

    var corrupt = Path.Combine(root, "corrupt.zip");
    File.Copy(archive, corrupt);
    using (var zip = ZipFile.Open(corrupt, ZipArchiveMode.Update))
    {
        zip.GetEntry("saves/a/slot")!.Delete();
        using var entry = zip.CreateEntry("saves/a/slot").Open();
        entry.WriteByte(69);
    }
    Reject<InvalidDataException>(() => snapshots.Restore(restored, restored.Players[0], corrupt), "Validação SHA-256 na restauração");

    var fakeBin = Path.GetDirectoryName(settings.Clancy)!;
    var fakePackage = Clancy.PackageRoot(settings.Clancy);
    foreach (var binary in Directory.EnumerateFiles(AppContext.BaseDirectory))
    {
        File.Copy(binary, Path.Combine(fakeBin, Path.GetFileName(binary)), overwrite: true);
        File.Copy(binary, Path.Combine(fakePackage, Path.GetFileName(binary)), overwrite: true);
    }
    var testProgram = OperatingSystem.IsWindows() ? "Launcher.Core.Tests.exe" : "Launcher.Core.Tests";
    File.Copy(Path.Combine(fakeBin, testProgram), settings.Clancy, overwrite: true);
    var officialLauncher = Path.Combine(fakePackage, Clancy.LauncherName);
    File.Copy(Path.Combine(fakePackage, testProgram), officialLauncher);
    Environment.SetEnvironmentVariable("DOTNET_ROOT_X64", Path.GetFullPath(Path.Combine(
        System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..")));
    var configuredLauncher = store.Load() with { Clancy = officialLauncher };
    store.Save(configuredLauncher);
    var launch = clancy.StartInfo(configuredLauncher, second);
    Check(Clancy.FindRuntime(officialLauncher) == settings.Clancy && launch.FileName == settings.Clancy &&
        launch.WorkingDirectory == fakePackage && Clancy.ReadDisplayOptions(officialLauncher)?.Console == "series-x",
        "Launcher oficial localiza bin\\clancy.exe e consulta a prévia sem alterar a seleção salva");
    var session = await clancy.RunAsync(second.Id);
    Check(session.ExitCode == 0 && session.LocalBackup is not null && session.DriveCopies == 1 &&
        session.BackupError is null && session.DriveError is null &&
        File.ReadAllText(Directory.GetFiles(store.Logs, "*.out.log").Single()).Contains("Clancy simulado"),
        "Execução direta simulada, captura de saída e backup pós-jogo");
    Check(File.Exists(Path.Combine(store.ProfileData(restored, second), Store.TitleId, "saves", "teste-sessao")) &&
        !File.Exists(Path.Combine(restoredTitle, "saves", "teste-sessao")), "Jogo simulado gravou somente no perfil selecionado");
    var nativeFolder = Path.GetDirectoryName(nativeProgram)!;
    Directory.CreateDirectory(nativeFolder);
    foreach (var binary in Directory.EnumerateFiles(AppContext.BaseDirectory))
        File.Copy(binary, Path.Combine(nativeFolder, Path.GetFileName(binary)));
    File.WriteAllText(Path.Combine(fakePackage, "engine-native"), "");
    Reject<IOException>(() => clancy.StartInfo(configuredLauncher, second), "Motor nativo sem preparação bloqueia a execução");
    File.Copy(Path.Combine(nativeFolder, testProgram), nativeProgram);
    foreach (var name in new[] { "render.pack", "clancy_native.dll", "clancy-native.exe" })
        File.WriteAllText(Path.Combine(nativeFolder, name), "synthetic");
    var readyStamp = string.Join(' ', new[] { Path.Combine(nativeFolder, "clancy_native.dll"),
        Path.Combine(nativeFolder, "clancy-native.exe"), configuredLauncher.Game }.Select(NativeEngine.Stamp));
    File.WriteAllText(Path.Combine(nativeFolder, "ready.txt"), $"3.1.0 {readyStamp}\tPlaca");
    Reject<IOException>(() => clancy.StartInfo(configuredLauncher, second), "Preparação de outra versão do Clancy bloqueia a execução");
    File.WriteAllText(Path.Combine(nativeFolder, "ready.txt"), $"3.1.1 {readyStamp}\tPlaca");
    var nativeSession = await clancy.RunAsync(second.Id);
    Check(nativeSession.ExitCode == (OperatingSystem.IsWindows() ? 3 : 0) && nativeSession.BackupError is null && nativeSession.LocalBackup is not null &&
        File.ReadAllText(Path.Combine(store.ProfileData(restored, second), Store.TitleId, "saves", "teste-nativo")) == "0 series-s",
        "Motor nativo simulado é acompanhado após se reabrir, com backup somente no fim");
    using (var zip = ZipFile.OpenRead(nativeSession.LocalBackup!))
        Check(zip.GetEntry("saves/teste-nativo") is not null, "Backup pós-jogo contém o save do motor nativo");
    var history = new PlayHistory(store);
    Check(history.Read(second.Id).Count == 0, "Clancy sem janela de jogo não registra tempo");
    var start = new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero);
    var older = new PlaySession(start, TimeSpan.FromMinutes(90));
    var latest = new PlaySession(start.AddDays(1), TimeSpan.FromMinutes(25));
    history.Record(second.Id, older);
    history.Record(second.Id, latest);
    Check(history.Read(second.Id).SequenceEqual(new[] { latest, older }) && history.Read(first.Id).Count == 0,
        "Sessões persistentes, ordenadas e isoladas pelo GUID do perfil");
    Check(!store.Load().DiscordPresence && JsonSerializer.Serialize(DiscordPresence.Activity(start)).Contains("large_image"),
        "Discord desativado por padrão e atividade com a capa do jogo");
    // Importação de saves jogados diretamente pelo Clancy (dados sintéticos, loja separada)
    var importStore = new Store(Path.Combine(root, "importação"), Path.Combine(root, "local-importação"));
    var importer = new Snapshots(importStore);
    var carla = new Player(Guid.NewGuid(), "Carla");
    var importSettings = settings with { Players = [first, carla] };
    importStore.Save(importSettings);
    var carlaTitle = Path.Combine(importStore.ProfileData(importSettings, carla), Store.TitleId);
    Directory.CreateDirectory(Path.Combine(carlaTitle, "saves"));
    File.WriteAllText(Path.Combine(carlaTitle, "saves", "antigo"), "save antigo da Carla");
    var directData = Path.Combine(root, "clancy direto");
    var directTitle = Path.Combine(directData, Store.TitleId);
    Directory.CreateDirectory(Path.Combine(directTitle, "saves", "slot"));
    Directory.CreateDirectory(Path.Combine(directTitle, "storage"));
    File.WriteAllText(Path.Combine(directTitle, "saves", "slot", "progresso"), "jogado direto no Clancy");
    File.WriteAllText(Path.Combine(directTitle, "storage", "cache"), "storage direto");
    Check(Snapshots.ResolveSaveSource(directData) == directTitle && Snapshots.ResolveSaveSource(directTitle) == directTitle &&
        Snapshots.ResolveSaveSource(Path.Combine(directTitle, "saves")) == directTitle &&
        Snapshots.ResolveSaveSource(Path.Combine(directTitle, "storage")) == directTitle,
        "Importação aceita pasta data, pasta do título, saves ou storage");
    var inspected = importer.InspectSaveSource(directData);
    Check(inspected.Files == 2 && inspected.Bytes == "jogado direto no Clancy".Length + "storage direto".Length,
        "Importação resume arquivos e tamanho antes de confirmar");
    Reject<InvalidDataException>(() => importer.Import(importSettings, carla, Path.Combine(root, "inexistente")), "Importação rejeita pasta sem saves");
    var emptyData = Path.Combine(root, "vazio", Store.TitleId, "saves");
    Directory.CreateDirectory(emptyData);
    Reject<InvalidDataException>(() => importer.Import(importSettings, carla, emptyData), "Importação rejeita saves vazios");
    Reject<InvalidDataException>(() => importer.Import(importSettings, first, settings.ExistingData),
        "Importação rejeita a pasta ativa do próprio perfil");
    Check(importStore.Load().Players[1] == carla, "Importação recusada mantém o perfil ativo");
    var imported = importer.Import(importSettings, carla, directData);
    var importedPlayer = imported.Settings.Players[1];
    var importedTitle = Path.Combine(importStore.ProfileData(imported.Settings, importedPlayer), Store.TitleId);
    Check(importedPlayer.RestoredVersion is not null && importStore.Load().Players[1] == importedPlayer && imported.Source.Files == 2 &&
        File.ReadAllText(Path.Combine(importedTitle, "saves", "slot", "progresso")) == "jogado direto no Clancy" &&
        File.ReadAllText(Path.Combine(importedTitle, "storage", "cache")) == "storage direto" &&
        File.ReadAllText(Path.Combine(directTitle, "saves", "slot", "progresso")) == "jogado direto no Clancy",
        "Importação verifica a cópia, ativa a pasta nova e mantém a origem intacta");
    Check(File.ReadAllText(Path.Combine(carlaTitle, "saves", "antigo")) == "save antigo da Carla" &&
        importer.ListLocal(carla).Count == 1, "Importação preserva a pasta anterior e cria backup dos saves atuais");
    var importedBackup = importer.Create(imported.Settings, importedPlayer);
    Check(importedBackup is not null && importer.Create(imported.Settings, importedPlayer) == importedBackup,
        "Perfil importado gera backup verificável");

    var articles = RockstarNews.Parse("""
        <a href="/newswire/article/a1">Link sem metadados</a>
        <a href="https://site.invalid/newswire/article/a2"><h4>Fonte externa</h4><p>December 12, 2026</p></a>
        <a href="/newswire/article/a3?ref=demo"><h4>Clássicos &amp; novidades</h4><p>December 1, 2026</p></a>
        <a href="/newswire/article/a4"><h4>Nova publicação</h4><p>December 10, 2026</p></a>
        <a href="/newswire/article/a4"><h4>Nova publicação duplicada</h4><p>December 10, 2026</p></a>
        """);
    Check(articles.Count == 2 && articles[0].Title == "Nova publicação" &&
        articles[1].Title == "Clássicos & novidades" && articles[1].Url.Query.Length == 0,
        "Metadados do Newswire validados, ordenados e deduplicados");
    var articleImage = RockstarNews.FindArticleImage("""
        <meta name="twitter:image" content="https://media-rockstargames-com.akamaized.net/fallback.jpg">
        <meta property="og:image" content="https://external.invalid/cover.jpg">
        <meta content='https://media-rockstargames-com.akamaized.net/cover.jpg?w=640&amp;h=360' property='og:image'>
        """, articles[0].Url);
    Check(articleImage?.PathAndQuery == "/cover.jpg?w=640&h=360" &&
        RockstarNews.FindArticleImage("""<meta property="og:image" content="http://rockstargames.com/insecure.jpg">""",
            articles[0].Url) is null, "Capa Open Graph oficial tem prioridade e o endereço é validado");

    if (args.Length == 2 && args[0] == "--drive-probe")
    {
        var probe = settings with { DriveFolder = args[1] };
        Check(snapshots.Export(probe, first) == 1, "Exportação de save sintético ao Drive para computador");
        var cloudArchive = Path.Combine(Snapshots.DriveDestination(probe, first), Path.GetFileName(archive));
        var fromDrive = snapshots.Restore(probe, first, cloudArchive);
        var recoveredData = store.ProfileData(fromDrive, fromDrive.Players[0]);
        Check(File.ReadAllText(Path.Combine(recoveredData, Store.TitleId, "saves", "a", "slot")) == "sintético" &&
            File.ReadAllText(Path.Combine(recoveredData, Store.TitleId, "storage", "b", "settings")) == "configuração sintética",
            "Restauração a partir do ZIP na unidade do Google Drive");
        Console.WriteLine($"PROBE {cloudArchive}");
        Console.WriteLine($"SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(archive)))}");
    }
    var updatedArchive = snapshots.Create(settings, first) ?? throw new Exception("Sem backup atualizado");
    Reject<InvalidDataException>(() => snapshots.Export(settings, first), "Cópia antiga divergente é reportada");
    Snapshots.VerifyCopy(updatedArchive, Path.Combine(Path.GetDirectoryName(exported)!, Path.GetFileName(updatedArchive)));
    Check(true, "Cópia mais recente enviada apesar de um conflito antigo");
}
finally { Directory.Delete(root, recursive: true); }

static void Check(bool valid, string name)
{
    if (!valid)
        throw new Exception($"Falhou: {name}");
    Console.WriteLine($"OK {name}");
}

static void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { Check(true, name); return; }
    throw new Exception($"A operação deveria falhar: {name}");
}
