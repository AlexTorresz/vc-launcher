using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Launcher.Core;
using Microsoft.Win32;

namespace Launcher.Desktop;

internal static class PreviewText
{
    public static string ConsoleName(string console) => console == "series-x" ? "Series X" : "Series S";

    public static string Parameters(ClancyDisplayOptions options) => string.Join(" • ", new[]
    {
        ConsoleName(options.Console), options.Resolution, options.DisplayMode, options.Upscaler
    }.Where(value => !string.IsNullOrWhiteSpace(value) &&
        !string.Equals(value, "default", StringComparison.OrdinalIgnoreCase)));
}

public partial class SettingsWindow : Window
{
    private readonly Settings settings;
    private readonly Store store;

    public Settings? Result { get; private set; }

    public SettingsWindow(Settings settings, Store store)
    {
        InitializeComponent();
        this.settings = settings;
        this.store = store;
        MaxHeight = Math.Min(MaxHeight, SystemParameters.WorkArea.Height);
        ClancyPath.Text = settings.Clancy;
        GamePath.Text = settings.Game;
        ExistingPath.Text = settings.ExistingData;
        CachePath.Text = settings.Cache;
        DrivePath.Text = settings.DriveFolder;
        FallbackConsole.SelectedValue = settings.Console;
        ShareDiscord.IsChecked = settings.DiscordPresence;
        DiscordId.Text = settings.DiscordApplicationId;
        ClancyPath.TextChanged += (_, _) =>
        {
            PreviewResult.Text = "";
            RefreshRuntimeStatus();
        };
        Activated += (_, _) => RefreshRuntimeStatus();
        RefreshRuntimeStatus();
    }

    private void OpenAssets(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(store.ProfileAssets);
            Directory.CreateDirectory(store.BackgroundAssets);
            Directory.CreateDirectory(Path.GetDirectoryName(store.LauncherIcon)!);
            Process.Start(new ProcessStartInfo(store.Assets) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Error.Text = ex.Message;
            Error.Visibility = Visibility.Visible;
        }
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var field = (TextBox)button.Tag;
        if (field == ClancyPath)
        {
            var dialog = new OpenFileDialog
            {
                Title = $"Selecionar {Clancy.LauncherName}",
                Filter = $"Clancy Launcher|{Clancy.LauncherName}|Runtime do Clancy|{Clancy.RuntimeName}",
                FilterIndex = string.Equals(Path.GetFileName(field.Text.Trim()), Clancy.RuntimeName,
                    StringComparison.OrdinalIgnoreCase) ? 2 : 1
            };
            if (dialog.ShowDialog(this) == true)
                field.Text = dialog.FileName;
        }
        else if (field == GamePath)
        {
            const string filename = "game_scarlett_master.exe";
            var dialog = new OpenFileDialog { Filter = $"{filename}|{filename}", Title = $"Selecionar {filename}" };
            if (dialog.ShowDialog(this) == true)
                field.Text = dialog.FileName;
        }
        else
        {
            var dialog = new OpenFolderDialog { InitialDirectory = Directory.Exists(field.Text) ? field.Text : "" };
            if (dialog.ShowDialog(this) == true)
                field.Text = dialog.FolderName;
        }
    }

    private void RefreshRuntimeStatus()
    {
        var path = ClancyPath.Text.Trim();
        ClancyRuntimeStatus.Text = Clancy.IsInstallSelection(path) && Clancy.FindRuntime(path) is null
            ? Clancy.MissingRuntimeMessage : "";
        ClancyRuntimeStatus.Visibility = ClancyRuntimeStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void ReadClancyPreview(object sender, RoutedEventArgs e)
    {
        var path = ClancyPath.Text.Trim();
        ReadPreview.IsEnabled = false;
        PreviewResult.Text = "Lendo a prévia…";
        try
        {
            var preview = await Task.Run(() => Clancy.ReadDisplayOptions(path));
            if (path == ClancyPath.Text.Trim())
                PreviewResult.Text = preview is null ? "Launcher original ausente. Será usado o console alternativo." :
                    PreviewText.Parameters(preview);
        }
        catch (Exception ex)
        {
            if (path == ClancyPath.Text.Trim())
                PreviewResult.Text = ex.Message;
        }
        finally { ReadPreview.IsEnabled = true; }
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        try
        {
            var clancy = ClancyPath.Text.Trim();
            var game = GamePath.Text.Trim();
            if (!Clancy.IsInstallSelection(clancy))
                throw new IOException($"Selecione {Clancy.LauncherName} pelo caminho completo.");
            if (!ValidExecutable(game, "game_scarlett_master.exe"))
                throw new IOException("Selecione game_scarlett_master.exe pelo caminho completo.");

            var root = Clancy.PackageRoot(clancy);
            var existing = ExistingPath.Text.Trim();
            var cache = CachePath.Text.Trim();
            var drive = DrivePath.Text.Trim();
            var shareDiscord = ShareDiscord.IsChecked == true;
            var discordId = DiscordId.Text.Trim();
            if (shareDiscord && !DiscordPresence.IsValidId(discordId))
                throw new InvalidDataException("Informe um Application ID válido para habilitar a atividade no Discord.");
            if ((existing.Length > 0 && !Path.IsPathFullyQualified(existing)) ||
                (cache.Length > 0 && !Path.IsPathFullyQualified(cache)) ||
                (drive.Length > 0 && (!Path.IsPathFullyQualified(drive) || !Directory.Exists(drive))))
                throw new IOException("Use caminhos completos. Selecione uma pasta acessível para o Drive.");

            Result = settings with
            {
                Clancy = clancy,
                Game = game,
                Console = (string)FallbackConsole.SelectedValue,
                ExistingData = existing.Length == 0 ? Path.Combine(root, "data") : existing,
                Cache = cache.Length == 0 ? Path.Combine(root, "cache") : cache,
                DriveFolder = drive,
                DiscordPresence = shareDiscord,
                DiscordApplicationId = discordId
            };
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Error.Text = ex.Message;
            Error.Visibility = Visibility.Visible;
        }
    }

    private static bool ValidExecutable(string path, string filename) =>
        Path.IsPathFullyQualified(path) && File.Exists(path) &&
        string.Equals(Path.GetFileName(path), filename, StringComparison.OrdinalIgnoreCase);
}

public partial class ProfileWindow : Window
{
    private readonly int initialAvatar;
    public string PlayerName => DisplayName.Text.Trim();
    public bool UseExisting => Existing.IsChecked == true;
    public int PlayerAvatar => Avatars.SelectedItem is AvatarOption selected ? selected.Number : initialAvatar;

    public ProfileWindow(bool originalExists, string? linkedProfile, string profileAssets, Player? editing = null)
    {
        initialAvatar = editing?.Avatar ?? Player.DefaultAvatar;
        InitializeComponent();
        var options = LauncherArtwork.ListAvatars(profileAssets);
        Avatars.ItemsSource = options;
        Avatars.SelectedValue = initialAvatar;
        Avatars.Visibility = options.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AvatarHint.Text = options.Count switch
        {
            0 => @"Adicione imagens pfp-1.png, pfp-2.png e outras à pasta assets\profiles.",
            1 => "1 foto disponível",
            _ => $"{options.Count} fotos disponíveis"
        };
        if (editing is not null)
        {
            Title = "Editar perfil";
            Confirm.Content = "Salvar alterações";
            DisplayName.Text = editing.Name;
            SaveHelp.Visibility = Visibility.Collapsed;
            return;
        }

        ExistingOption.Visibility = originalExists && linkedProfile is null ? Visibility.Visible : Visibility.Collapsed;
        if (linkedProfile is not null)
            SaveHelp.Text = $"Os saves originais do Clancy já estão vinculados a {linkedProfile}. " +
                "Este perfil terá saves próprios. O cache local é compartilhado.";
    }

    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (Confirm is not null)
            Confirm.IsEnabled = PlayerName.Length > 0;
    }

    private void ConfirmProfile(object sender, RoutedEventArgs e) => DialogResult = true;
}
