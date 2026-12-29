using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Launcher.Core;

namespace Launcher.Desktop;

public partial class MainWindow : Window
{
    private readonly Store store;
    private readonly Clancy clancy;
    private readonly Snapshots snapshots;
    private readonly PlayHistory playHistory;
    private readonly RockstarNews news;
    private readonly CancellationTokenSource windowClosed = new();
    private Settings settings = new();
    private bool busy;
    private int previewRequest;
    private string? previewState;
    private Player? SelectedPlayer => (Profiles.SelectedItem as ProfileChoice)?.Player;

    private sealed record ProfileChoice(Player Player, BitmapImage? Photo)
    {
        public string Name => Player.Name;
        public Guid Id => Player.Id;
    }

    private sealed record NewsCard(NewsArticle Article, BitmapImage? Photo);

    public MainWindow() : this(new Store(AppContext.BaseDirectory)) { }

    internal MainWindow(Store store)
    {
        InitializeComponent();
        this.store = store;
        clancy = new(store);
        snapshots = new(store);
        playHistory = new(store);
        news = new(store);
        VersionLabel.Text = $"v{typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} • x64";
        Loaded += (_, _) => Initialize();
        Closed += (_, _) => windowClosed.Cancel();
    }

    private void Initialize()
    {
        try
        {
            Refresh(store.Load());
            LoadArtwork();
            SetStatus(settings.Players.Count == 0 ? "Crie um perfil para começar." : "Selecione seu perfil para continuar.");
            Profiles.Focus();
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
        _ = RotateBackgroundsAsync();
        _ = LoadNewsAsync();
    }

    private void LoadArtwork()
    {
        LoadImage(Logo, "logo.png", 512);
        GameTitle.Visibility = Logo.Source is null ? Visibility.Visible : Visibility.Collapsed;
        Icon = LauncherArtwork.LoadIcon(store.LauncherIcon);
        CaptionIcon.Source = Icon;
        CaptionIcon.Visibility = Icon is null ? Visibility.Collapsed : Visibility.Visible;
        CaptionEmblem.Visibility = Icon is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LoadImage(Image control, string filename, int width)
    {
        control.Source = LauncherArtwork.LoadFile(Path.Combine(store.Assets, filename), width);
        control.Visibility = control.Source is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RotateBackgroundsAsync()
    {
        var token = windowClosed.Token;
        try
        {
            var first = await Task.Run(() => LauncherArtwork.LoadNextBackground(store.BackgroundAssets, null), token);
            var image = first?.Image ??
                await Task.Run(() => LauncherArtwork.LoadFile(Path.Combine(store.Assets, "background.jpg"), 1920), token);
            token.ThrowIfCancellationRequested();
            SetBackdrop(image);
            var currentPath = first?.Path;

            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(50), token);
                var next = await Task.Run(() => LauncherArtwork.LoadNextBackground(store.BackgroundAssets, currentPath), token);
                token.ThrowIfCancellationRequested();
                if (next is not { } background)
                    continue;

                if (SystemParameters.ClientAreaAnimation)
                    await FadeToBackgroundAsync(background.Image, token);
                else
                    SetBackdrop(background.Image);
                currentPath = background.Path;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void SetBackdrop(BitmapImage? image)
    {
        Backdrop.Source = image;
        Backdrop.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        SunsetArtwork.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task FadeToBackgroundAsync(BitmapImage image, CancellationToken token)
    {
        IncomingBackdrop.Source = image;
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.4))
        {
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        animation.Completed += (_, _) => completed.TrySetResult();
        BackdropTransition.BeginAnimation(OpacityProperty, animation);
        try
        {
            await completed.Task.WaitAsync(token);
            SetBackdrop(image);
        }
        finally
        {
            BackdropTransition.BeginAnimation(OpacityProperty, null);
            IncomingBackdrop.Source = null;
        }
    }

    private async Task LoadNewsAsync()
    {
        var token = windowClosed.Token;
        var cached = await Task.Run(() => ToCards(news.ReadCache()));
        if (token.IsCancellationRequested)
            return;
        NewsItems.ItemsSource = cached.Cards;
        NewsStatus.Text = cached.UpdatedAt is null ? "Buscando notícias…" : "Atualizando notícias…";
        try
        {
            var feed = await Task.Run(async () => ToCards(await news.RefreshAsync(token)), token);
            if (token.IsCancellationRequested)
                return;
            NewsItems.ItemsSource = feed.Cards;
            NewsStatus.Text = "";
            NewsStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or OperationCanceledException or RegexMatchTimeoutException)
        {
            if (!token.IsCancellationRequested)
                NewsStatus.Text = cached.UpdatedAt is not { } updatedAt
                    ? "Notícias indisponíveis. Abra o Newswire para consultar a Rockstar."
                    : $"Última atualização em {updatedAt.ToLocalTime():dd/MM/yyyy HH:mm}";
        }
    }

    private static (DateTimeOffset? UpdatedAt, NewsCard[] Cards) ToCards(NewsFeed? feed) =>
        (feed?.UpdatedAt, feed?.Articles.Select(article =>
        {
            if (article.Image is not { Length: > 0 } data)
                return new NewsCard(article, null);
            using var stream = new MemoryStream(data, writable: false);
            return new NewsCard(article, LauncherArtwork.Decode(stream, 720));
        }).ToArray() ?? []);

    private void OpenNewswire(object sender, RoutedEventArgs e) => OpenNewsLink(RockstarNews.Newswire);

    private void OpenArticle(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Uri url })
            OpenNewsLink(url);
    }

    private void OpenNewsLink(Uri url)
    {
        try { Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private void Refresh(Settings updated, Guid? selected = null)
    {
        settings = updated;
        var avatars = settings.Players.Select(player => player.Avatar).Append(Player.DefaultAvatar).Distinct()
            .ToDictionary(number => number, number => LauncherArtwork.LoadFile(
                LauncherArtwork.AvatarFile(store.ProfileAssets, number), 128));
        var choices = settings.Players.Select(player => new ProfileChoice(player,
            avatars[player.Avatar] ?? avatars[Player.DefaultAvatar])).ToArray();
        Profiles.ItemsSource = choices;
        Profiles.SelectedItem = choices.FirstOrDefault(choice => choice.Id == selected);
        RefreshActions();
        _ = RefreshClancyPreview(updated);
    }

    private void ProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshActions();
        if (StatusDetail?.Text != "Orientação")
            return;
        if (SelectedPlayer is null)
            SetStatus(settings.Players.Count == 0 ? "Crie um perfil para começar." : "Selecione seu perfil para continuar.");
        else
            SetStatus(Play.IsEnabled
                ? "Perfil selecionado. Você já pode jogar ou gerenciar os backups."
                : "Confira os executáveis em Configurações para habilitar Jogar.");
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void ToggleWindowSize(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void CloseWindow(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(KeepMaximizedWindowInWorkArea);
    }

    private static IntPtr KeepMaximizedWindowInWorkArea(IntPtr window, int message, IntPtr wParam,
        IntPtr lParam, ref bool handled)
    {
        const int getMinMaxInfo = 0x0024;
        const uint nearestMonitor = 2;
        if (message != getMinMaxInfo)
            return IntPtr.Zero;

        var monitor = MonitorFromWindow(window, nearestMonitor);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return IntPtr.Zero;

        // The custom chrome draws into the entire client area. Keep it clear of the taskbar.
        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        limits.MaxPosition = new NativePoint(info.Work.Left - info.Monitor.Left, info.Work.Top - info.Monitor.Top);
        limits.MaxSize = new NativePoint(info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        Marshal.StructureToPtr(limits, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct NativePoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private void ArrangeLowerPanels(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged)
            return;

        var sideBySide = e.NewSize.Width >= 1240;
        Grid.SetColumnSpan(NewsAndActions, sideBySide ? 1 : 2);
        Grid.SetRow(ProfileInformation, sideBySide ? 0 : 1);
        Grid.SetColumn(ProfileInformation, sideBySide ? 1 : 0);
        Grid.SetColumnSpan(ProfileInformation, sideBySide ? 1 : 2);
        ProfileInformation.Margin = sideBySide ? new Thickness(16, 0, 0, 0) : new Thickness(0, 10, 0, 0);
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        RefreshActions();
        if (Clancy.InstallState(settings.Clancy) != previewState)
            _ = RefreshClancyPreview(settings);
    }

    private void RefreshActions()
    {
        if (Play is null || EditProfileButton is null || SaveActions is null || ExecutableStatus is null || LastBackup is null || PlayTime is null)
            return;
        var player = SelectedPlayer;
        var clancyExists = Clancy.FindRuntime(settings.Clancy) is not null;
        var gameExists = File.Exists(settings.Game);
        Play.IsEnabled = !busy && player is not null && clancyExists && gameExists;
        EditProfileButton.IsEnabled = player is not null;
        SaveActions.Visibility = player is null ? Visibility.Collapsed : Visibility.Visible;
        ProfileSummary.Text = player is null ? "Selecione um perfil para começar" :
            $"Perfil ativo: {player.Name} ({(player.UseExistingData && player.RestoredVersion is null ? "Saves originais" : "Saves próprios")})";
        BackupMode.Text = player is null ? "Modo de backup: aguardando seleção de perfil" :
            string.IsNullOrWhiteSpace(settings.DriveFolder) ? "Modo de backup: apenas local (ZIP)" :
                "Modo de backup: local + Google Drive (SHA-256)";
        var clancyStatus = clancyExists ? "OK" : Clancy.IsInstallSelection(settings.Clancy) ? "runtime ausente" : "selecione a pasta";
        ExecutableStatus.Text = $"Clancy: {clancyStatus}  •  game_scarlett_master.exe: {(gameExists ? "OK" : "ausente")}";
        ExecutableStatus.Foreground = (Brush)FindResource(clancyExists && gameExists ? "TextSecondaryBrush" : "StatusErrorBrush");
        RefreshPlayTime(player);
        try
        {
            var latest = player is null ? null : snapshots.ListLocal(player).FirstOrDefault();
            LastBackup.Text = latest is null ? "Último backup local: nenhum" :
                $"Último backup local: {latest.LastWriteTime:dd/MM/yyyy HH:mm} • {Path.GetFileName(latest.Path)}";
        }
        catch (Exception) { LastBackup.Text = "Último backup local: indisponível"; }
    }

    private void RefreshPlayTime(Player? player)
    {
        PlayTime.Visibility = player is null ? Visibility.Collapsed : Visibility.Visible;
        if (player is null)
            return;
        try
        {
            var sessions = playHistory.Read(player.Id);
            if (sessions.FirstOrDefault() is not { } last)
            {
                PlayTime.Text = "Nenhuma sessão registrada";
                return;
            }
            var total = TimeSpan.FromSeconds(sessions.Sum(session => session.Duration.TotalSeconds));
            var lastPlayed = (last.StartedAt + last.Duration).ToLocalTime();
            PlayTime.Text = $"Tempo total: {FormatDuration(total)}  •  Última sessão: {FormatDuration(last.Duration)}" +
                $"  •  Última vez: {lastPlayed:dd/MM/yyyy HH:mm}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        {
            PlayTime.Text = "Histórico de jogo indisponível";
        }
    }

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalMinutes < 1 ? $"{(int)duration.TotalSeconds}s" : duration.TotalHours < 1
            ? $"{duration.Minutes}min" : $"{(long)duration.TotalHours}h {duration.Minutes:00}min";

    private async Task RefreshClancyPreview(Settings config)
    {
        var request = ++previewRequest;
        previewState = Clancy.InstallState(config.Clancy);
        var name = Clancy.DisplayName(config.Clancy);
        ClancyStatus.Text = $"{name}: consultando prévia…";
        ClancyParameters.Text = PreviewText.ConsoleName(config.Console);
        if (previewState is null)
        {
            if (Clancy.IsInstallSelection(config.Clancy))
            {
                ClancyStatus.Text = $"{name}: runtime ausente";
                ClancyParameters.Text = Clancy.MissingRuntimeMessage;
            }
            else
                ClancyStatus.Text = $"{name}: selecione a pasta do Clancy";
            return;
        }
        try
        {
            var preview = await Task.Run(() => Clancy.ReadDisplayOptions(config.Clancy));
            if (request != previewRequest)
                return;
            ClancyStatus.Text = preview is null ? $"{name}: launcher ausente • console alternativo" :
                $"{name}: prévia --dry-run ativa";
            if (preview is not null)
                ClancyParameters.Text = PreviewText.Parameters(preview, config);
        }
        catch (Exception ex)
        {
            if (request == previewRequest)
            {
                ClancyStatus.Text = $"{name}: prévia indisponível";
                ClancyParameters.Text = ex.Message;
            }
        }
    }

    private async Task Work(string activity, Func<(string Message, bool HasError)> action)
    {
        if (busy)
            return;
        SetBusy(true, activity);
        try
        {
            var result = await Task.Run(action);
            SetStatus(result.Message, result.HasError ? "Erro" : "Concluído");
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool value, string? message = null)
    {
        busy = value;
        SaveActions.IsEnabled = !value;
        if (value)
            Play.IsEnabled = false;
        HeaderControls.IsEnabled = !value;
        OperationProgress.IsIndeterminate = value;
        OperationProgress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        if (message is not null)
            SetStatus(message, "Em andamento");
        if (!value)
            RefreshActions();
    }

    private void SetStatus(string message, string state = "Orientação")
    {
        Status.Text = message;
        StatusDetail.Text = state;
        StatusDot.Fill = (Brush)FindResource(state switch
        {
            "Em andamento" => "AccentAmberBrush",
            "Concluído" => "StatusSuccessBrush",
            "Erro" => "StatusErrorBrush",
            _ => "TextSecondaryBrush"
        });
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(Status);
        peer?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private bool? ShowModal(Window dialog)
    {
        dialog.Owner = this;
        ModalScrim.Visibility = Visibility.Visible;
        try { return dialog.ShowDialog(); }
        finally { ModalScrim.Visibility = Visibility.Collapsed; }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        e.Cancel = busy;
        if (busy)
            SetStatus("Aguarde o término da operação em andamento.", "Em andamento");
    }

    private async void PlayGame(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is Player player)
            await Work($"Sessão de {player.Name} · O backup será feito ao sair do jogo.",
                () =>
                {
                    var session = clancy.RunAsync(player.Id).GetAwaiter().GetResult();
                    return (session.Summary, session.ExitCode != 0 || session.BackupError is not null ||
                        session.DriveError is not null || session.HistoryError is not null);
                });
    }

    private async void Backup(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player selected)
            return;
        await Work("Verificando saves e copiando backups…", () =>
        {
            using var lease = clancy.Acquire();
            var current = store.Load();
            var player = current.Players.Single(p => p.Id == selected.Id);
            var local = snapshots.Create(current, player);
            try
            {
                var count = snapshots.Export(current, player);
                var message = count > 0
                    ? $"Backups verificados na pasta do Drive: {count}. Confirme o upload no Drive web."
                    : local is null ? "Este perfil ainda não tem saves para copiar." : "Backup local verificado.";
                return (message, false);
            }
            catch (Exception ex)
            {
                return ($"Backups locais preservados. Falha na cópia para o Drive: {ex.Message}", true);
            }
        });
    }

    private async void Restore(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player selected)
            return;
        try
        {
            var picker = BackupPicker(selected, restore: true);
            if (ShowModal(picker) != true || picker.Archive is not string archive)
                return;
            Settings? restored = null;
            await Work("Validando o SHA-256 e restaurando os dados em uma pasta nova…", () =>
            {
                using var lease = clancy.Acquire();
                var current = store.Load();
                restored = snapshots.Restore(current, current.Players.Single(p => p.Id == selected.Id), archive, picker.ExpectedSha256);
                return ($"SHA-256 conferido. Backup restaurado no perfil {selected.Name}.", false);
            });
            if (restored is not null)
                Refresh(restored, selected.Id);
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private async void ImportSaves(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player selected)
            return;
        try
        {
            var start = Directory.Exists(settings.ExistingData) ? settings.ExistingData : "";
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Selecionar a pasta de saves do Clancy", InitialDirectory = start };
            if (picker.ShowDialog(this) != true)
                return;
            var origin = await Task.Run(() => snapshots.InspectSaveSource(picker.FolderName));
            ModalScrim.Visibility = Visibility.Visible;
            MessageBoxResult answer;
            try
            {
                answer = MessageBox.Show(this, $"Importar {origin.Files} arquivo(s) ({origin.Bytes / 1048576.0:0.#} MB), última alteração em " +
                    $"{origin.LastWriteTime:g}, para o perfil {selected.Name}?\n\nOrigem: {origin.Title}\n\n" +
                    "Os saves atuais deste perfil serão copiados para um backup e continuarão no disco. " +
                    "Os dados importados entram em uma pasta nova e só são ativados após a verificação SHA-256.",
                    "Importar saves", MessageBoxButton.YesNo, MessageBoxImage.Question);
            }
            finally { ModalScrim.Visibility = Visibility.Collapsed; }
            if (answer != MessageBoxResult.Yes)
                return;
            ImportResult? imported = null;
            await Work("Copiando e verificando os saves em uma pasta nova…", () =>
            {
                using var lease = clancy.Acquire();
                var current = store.Load();
                imported = snapshots.Import(current, current.Players.Single(p => p.Id == selected.Id), origin.Title);
                return ($"{imported.Source.Files} arquivo(s) importados e verificados no perfil {selected.Name}. Os saves anteriores foram preservados.", false);
            });
            if (imported is not null)
                Refresh(imported.Settings, selected.Id);
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private void VerifyDownload(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player selected)
            return;
        try
        {
            var picker = BackupPicker(selected, restore: false);
            ShowModal(picker);
            if (picker.DownloadMatches is bool matches)
                SetStatus(matches ? "SHA-256 conferido. A cópia baixada corresponde ao backup local." :
                    "A verificação SHA-256 da cópia baixada falhou. Confira o ZIP selecionado.", matches ? "Concluído" : "Erro");
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private void OpenDriveFolder(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player selected)
            return;
        try
        {
            if (string.IsNullOrWhiteSpace(settings.DriveFolder))
                throw new IOException("Selecione a pasta do Drive nas Configurações.");
            var folder = Snapshots.DriveDestination(settings, selected);
            if (!Directory.Exists(folder))
                throw new IOException("A pasta deste perfil ainda não está disponível. Faça um backup com o Drive conectado.");
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private BackupWindow BackupPicker(Player player, bool restore) =>
        new(player, snapshots.ListLocal(player), restore, path => snapshots.CompareDownload(settings, player, path));

    private void Configure(object sender, RoutedEventArgs e)
    {
        try
        {
            using var lease = clancy.Acquire();
            var dialog = new SettingsWindow(store.Load(), store);
            var saved = ShowModal(dialog);
            LoadArtwork();
            if (saved != true || dialog.Result is not Settings updated)
                return;
            var selected = SelectedPlayer?.Id;
            store.Save(updated);
            Refresh(updated, selected);
            if (Clancy.FindRuntime(updated.Clancy) is null)
                SetStatus($"Configurações salvas. {Clancy.MissingRuntimeMessage}");
            else
                SetStatus("Configurações salvas.", "Concluído");
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private void AddProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            using var lease = clancy.Acquire();
            var current = store.Load();
            if (string.IsNullOrWhiteSpace(current.Clancy) || string.IsNullOrWhiteSpace(current.Game))
            {
                SetStatus("Abra Configurações e selecione os executáveis antes de criar perfis.");
                return;
            }
            var hasOriginal = Path.IsPathFullyQualified(current.ExistingData) &&
                Directory.Exists(Path.Combine(current.ExistingData, Store.TitleId, "saves"));
            var linked = current.Players.FirstOrDefault(p => p.UseExistingData)?.Name;
            var dialog = new ProfileWindow(hasOriginal, linked, store.ProfileAssets);
            if (ShowModal(dialog) != true)
                return;
            var player = new Player(Guid.NewGuid(), dialog.PlayerName, dialog.UseExisting) { Avatar = dialog.PlayerAvatar };
            var updated = current with { Players = [.. current.Players, player] };
            var info = clancy.StartInfo(updated, player);
            if (!player.UseExistingData && Directory.Exists(current.ExistingData))
                Snapshots.CopyPreferences(Path.Combine(current.ExistingData, Store.TitleId),
                    Path.Combine(info.Environment["CLANCY_DATA_DIR"]!, Store.TitleId));
            store.Save(updated);
            Refresh(updated, player.Id);
            SetStatus($"Perfil {player.Name} criado.", "Concluído");
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private void EditProfile(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player player)
            return;

        try
        {
            var dialog = new ProfileWindow(false, null, store.ProfileAssets, player);
            if (ShowModal(dialog) != true)
                return;

            using var lease = clancy.Acquire();
            var updated = store.UpdateProfile(player.Id, dialog.PlayerName, dialog.PlayerAvatar);
            Refresh(updated, player.Id);
            SetStatus("Perfil atualizado.", "Concluído");
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }

    private void CreateShortcut(object sender, RoutedEventArgs e)
    {
        if (SelectedPlayer is not Player player)
            return;
        try
        {
            var target = Path.Combine(store.Home, "GTA VI.exe");
            if (!File.Exists(target))
                throw new FileNotFoundException("GTA VI.exe precisa estar ao lado do launcher.");
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var label = string.Concat(player.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c) && !char.IsControl(c)));
            var path = Path.Combine(desktop, $"GTA VI - {label} ({player.Id.ToString("N")[..8]}).lnk");
            var comType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
            dynamic shell = Activator.CreateInstance(comType)!;
            try
            {
                dynamic shortcut = shell.CreateShortcut(path);
                try
                {
                    shortcut.TargetPath = target;
                    shortcut.WorkingDirectory = store.Home;
                    shortcut.Arguments = $"--profile {player.Id:N}";
                    var icon = LauncherArtwork.LoadIcon(store.LauncherIcon) is null ? target : store.LauncherIcon;
                    shortcut.IconLocation = $"{icon},0";
                    shortcut.Description = $"Iniciar GTA VI com os saves de {player.Name}";
                    shortcut.Save();
                }
                finally { Marshal.FinalReleaseComObject(shortcut); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
            SetStatus($"Atalho de {player.Name} criado na Área de Trabalho.", "Concluído");
        }
        catch (Exception ex) { SetStatus(ex.Message, "Erro"); }
    }
}
