using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Launcher.Core;

namespace Launcher.Desktop;

public partial class MainWindow : Window
{
    private readonly Store store = new(AppContext.BaseDirectory);
    private readonly Clancy clancy;
    private readonly Snapshots snapshots;
    private readonly PlayHistory playHistory;
    private readonly RockstarNews news;
    private readonly CancellationTokenSource windowClosed = new();
    private Settings settings = new();
    private bool busy;
    private int previewRequest;

    public MainWindow()
    {
        InitializeComponent();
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
        _ = LoadNewsAsync();
    }

    private void LoadArtwork()
    {
        LoadImage(Backdrop, "background.jpg");
        SunsetArtwork.Visibility = Backdrop.Source is null ? Visibility.Visible : Visibility.Collapsed;
        LoadImage(Logo, "logo.png");
        GameTitle.Visibility = Logo.Source is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LoadImage(Image control, string filename)
    {
        control.Source = null;
        control.Visibility = Visibility.Collapsed;
        var file = Path.Combine(store.Assets, filename);
        if (!File.Exists(file))
            return;
        try
        {
            using var input = File.OpenRead(file);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 1920;
            bitmap.StreamSource = input;
            bitmap.EndInit();
            bitmap.Freeze();
            control.Source = bitmap;
            control.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException or UnauthorizedAccessException) { }
    }

    private async Task LoadNewsAsync()
    {
        var token = windowClosed.Token;
        var cached = news.ReadCache();
        NewsItems.ItemsSource = cached?.Articles;
        NewsStatus.Text = cached is null ? "Buscando notícias…" : "Atualizando notícias…";
        try
        {
            var feed = await Task.Run(() => news.RefreshAsync(token), token);
            if (token.IsCancellationRequested)
                return;
            NewsItems.ItemsSource = feed.Articles;
            NewsStatus.Text = "";
            NewsStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or OperationCanceledException or RegexMatchTimeoutException)
        {
            if (!token.IsCancellationRequested)
                NewsStatus.Text = cached is null ? "Notícias indisponíveis. Abra o Newswire para consultar a Rockstar." :
                    $"Última atualização em {cached.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm}";
        }
    }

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
        Profiles.ItemsSource = settings.Players;
        Profiles.SelectedItem = settings.Players.FirstOrDefault(p => p.Id == selected);
        RefreshActions();
        _ = RefreshClancyPreview(updated);
    }

    private void ProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshActions();
        if (StatusDetail?.Text != "Orientação")
            return;
        if (Profiles.SelectedItem is not Player)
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

    private void OnActivated(object? sender, EventArgs e) => RefreshActions();

    private void RefreshActions()
    {
        if (Play is null || SaveActions is null || ExecutableStatus is null || LastBackup is null || PlayTime is null)
            return;
        var player = Profiles.SelectedItem as Player;
        var clancyExists = File.Exists(settings.Clancy);
        var gameExists = File.Exists(settings.Game);
        Play.IsEnabled = player is not null && clancyExists && gameExists;
        SaveActions.Visibility = player is null ? Visibility.Collapsed : Visibility.Visible;
        ProfileSummary.Text = player is null ? "Selecione um perfil para começar" :
            $"Perfil ativo: {player.Name} ({(player.UseExistingData && player.RestoredVersion is null ? "Saves originais" : "Saves próprios")})";
        BackupMode.Text = player is null ? "Modo de backup: aguardando seleção de perfil" :
            string.IsNullOrWhiteSpace(settings.DriveFolder) ? "Modo de backup: apenas local (ZIP)" :
                "Modo de backup: local + Google Drive (SHA-256)";
        ExecutableStatus.Text = $"clancy.exe: {(clancyExists ? "OK" : "ausente")}  •  game_scarlett_master.exe: {(gameExists ? "OK" : "ausente")}";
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
        ClancyStatus.Text = "Clancy 1.8.4: consultando prévia…";
        ClancyParameters.Text = PreviewText.ConsoleName(config.Console);
        if (!File.Exists(config.Clancy))
        {
            ClancyStatus.Text = "Clancy 1.8.4: executável ausente";
            return;
        }
        try
        {
            var preview = await Task.Run(() => Clancy.ReadDisplayOptions(config.Clancy));
            if (request != previewRequest)
                return;
            ClancyStatus.Text = preview is null ? "Clancy 1.8.4: launcher ausente • console alternativo" :
                "Clancy 1.8.4: prévia --dry-run ativa";
            if (preview is not null)
                ClancyParameters.Text = PreviewText.Parameters(preview);
        }
        catch (Exception ex)
        {
            if (request == previewRequest)
            {
                ClancyStatus.Text = "Clancy 1.8.4: prévia indisponível";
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
        Actions.IsEnabled = !value;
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
        if (Profiles.SelectedItem is Player player)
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
        if (Profiles.SelectedItem is not Player selected)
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
        if (Profiles.SelectedItem is not Player selected)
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

    private void VerifyDownload(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is not Player selected)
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
        if (Profiles.SelectedItem is not Player selected)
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
            var dialog = new SettingsWindow(store.Load(), store.Assets);
            var saved = ShowModal(dialog);
            LoadArtwork();
            if (saved != true || dialog.Result is not Settings updated)
                return;
            var selected = (Profiles.SelectedItem as Player)?.Id;
            store.Save(updated);
            Refresh(updated, selected);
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
            var dialog = new ProfileWindow(hasOriginal, linked);
            if (ShowModal(dialog) != true)
                return;
            var player = new Player(Guid.NewGuid(), dialog.PlayerName, dialog.UseExisting);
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

    private void CreateShortcut(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is not Player player)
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
