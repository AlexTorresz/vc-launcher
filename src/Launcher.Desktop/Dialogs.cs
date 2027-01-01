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

    public static string Parameters(ClancyDisplayOptions options, Settings settings) => string.Join(" • ", new[]
    {
        ConsoleName(options.Console), options.Native ? "Motor nativo" : "Motor normal", settings.Resolution switch
        {
            "" => options.Resolution, Displays.MonitorSize => "resolução do monitor", var size => size
        },
        settings.Monitor switch { "" => null, Displays.Primary => "monitor principal", var device => device.Replace(@"\\.\", "") },
        options.DisplayMode, options.Upscaler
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
        ClancyPath.Text = ClancyFolder.Find(settings.Clancy)?.Root ?? settings.Clancy;
        GamePath.Text = settings.Game;
        DrivePath.Text = settings.DriveFolder;
        FallbackConsole.SelectedValue = settings.Console;
        FillDisplayChoices();
        AddChoice(PerformanceChoice, "", "Usar as opções do Clancy");
        AddChoice(PerformanceChoice, Performance.Balanced, "Equilibrado (mantém o ray tracing)");
        AddChoice(PerformanceChoice, Performance.Maximum, "Máximo FPS (sem ray tracing)");
        AddChoice(PerformanceChoice, Performance.Extreme, "Extremo (ruas mais vazias, sem ray tracing)");
        PerformanceChoice.SelectedValue = settings.Performance;
        SplitLighting.IsChecked = settings.SplitLighting;
        ShareDiscord.IsChecked = settings.DiscordPresence;
        ClancyPath.TextChanged += (_, _) =>
        {
            PreviewResult.Text = "";
            RefreshRuntimeStatus();
        };
        Activated += (_, _) => RefreshRuntimeStatus();
        RefreshRuntimeStatus();
    }

    private void FillDisplayChoices()
    {
        var displays = Displays.List();
        AddChoice(MonitorChoice, "", "Usar a opção do Clancy");
        AddChoice(MonitorChoice, Displays.Primary, "O principal (o que o Windows escolhe)");
        for (var i = 0; i < displays.Count; i++)
        {
            var display = displays[i];
            AddChoice(MonitorChoice, display.Device, $"Monitor {i + 1}: {display.Width} × {display.Height}, {display.Hz} Hz" +
                (display.Name.Length > 0 ? $", {display.Name}" : "") + (display.Primary ? " (principal)" : ""));
        }
        if (settings.Monitor.Length > 0 && settings.Monitor != Displays.Primary && displays.All(d => d.Device != settings.Monitor))
            AddChoice(MonitorChoice, settings.Monitor, $"{settings.Monitor.Replace(@"\\.\", "")} (desconectado)");
        MonitorChoice.SelectedValue = settings.Monitor;

        AddChoice(ResolutionChoice, "", "Usar a opção do Clancy");
        AddChoice(ResolutionChoice, Displays.MonitorSize, "A do monitor escolhido");
        foreach (var size in Displays.Sizes)
            AddChoice(ResolutionChoice, size, SizeName(size));
        if (settings.Resolution.Length > 0 && settings.Resolution != Displays.MonitorSize && !Displays.Sizes.Contains(settings.Resolution))
            AddChoice(ResolutionChoice, settings.Resolution, SizeName(settings.Resolution));
        ResolutionChoice.SelectedValue = settings.Resolution;
    }

    private static string SizeName(string size) => size.Replace("x", " × ") + size switch
    {
        "3840x2160" => " (4K)",
        "5120x2160" or "3840x1600" or "3440x1440" or "2560x1080" => " (21:9)",
        "5120x1440" or "3840x1080" => " (32:9)",
        _ => ""
    };

    private static void AddChoice(ComboBox list, string value, string label) =>
        list.Items.Add(new ComboBoxItem { Tag = value, Content = label });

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
        if (field == GamePath)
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
        var folder = SelectedClancy();
        ClancyName.Text = Clancy.DisplayName(folder?.Executable);
        ClancyLocations.Text = folder is null ? "Escolha a pasta que contém o Clancy Launcher.exe. As pastas bin, data e cache são encontradas a partir dela." :
            $"Saves: {folder.Data}\nCache: {folder.Cache}";
        ClancyRuntimeStatus.Text = folder is null
            ? ClancyPath.Text.Trim().Length == 0 ? "" : "O Clancy não foi encontrado nesta pasta."
            : Clancy.FindRuntime(folder.Executable) is null ? Clancy.MissingRuntimeMessage : "";
        ClancyRuntimeStatus.Visibility = ClancyRuntimeStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private ClancyFolder? SelectedClancy() => ClancyFolder.Find(ClancyPath.Text)?.Keeping(settings);

    private async void ReadClancyPreview(object sender, RoutedEventArgs e)
    {
        var path = ClancyPath.Text.Trim();
        ReadPreview.IsEnabled = false;
        PreviewResult.Text = "Lendo a prévia…";
        try
        {
            var executable = SelectedClancy()?.Executable ?? throw new IOException("O Clancy não foi encontrado nesta pasta.");
            var preview = await Task.Run(() => Clancy.ReadDisplayOptions(executable));
            if (path == ClancyPath.Text.Trim())
                PreviewResult.Text = preview is null ? "Launcher original ausente. Será usado o console alternativo." :
                    PreviewText.Parameters(preview, SelectedDisplay(settings));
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
            var clancy = SelectedClancy() ??
                throw new IOException("Selecione a pasta do Clancy, a que contém o Clancy Launcher.exe.");
            var game = GamePath.Text.Trim();
            if (!ValidExecutable(game, "game_scarlett_master.exe"))
                throw new IOException("Selecione game_scarlett_master.exe pelo caminho completo.");

            var drive = DrivePath.Text.Trim();
            var shareDiscord = ShareDiscord.IsChecked == true;
            if (drive.Length > 0 && (!Path.IsPathFullyQualified(drive) || !Directory.Exists(drive)))
                throw new IOException("Use caminhos completos. Selecione uma pasta acessível para o Drive.");

            Result = SelectedDisplay(settings) with
            {
                Clancy = clancy.Executable,
                Game = game,
                Console = (string)FallbackConsole.SelectedValue,
                ExistingData = clancy.Data,
                Cache = clancy.Cache,
                DriveFolder = drive,
                DiscordPresence = shareDiscord
            };
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Error.Text = ex.Message;
            Error.Visibility = Visibility.Visible;
        }
    }

    private Settings SelectedDisplay(Settings current) => current with
    {
        Monitor = (string)MonitorChoice.SelectedValue, Resolution = (string)ResolutionChoice.SelectedValue,
        Performance = (string)PerformanceChoice.SelectedValue, SplitLighting = SplitLighting.IsChecked == true
    };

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
