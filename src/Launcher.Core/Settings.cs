using System.Text.Json;

namespace Launcher.Core;

public sealed record Player(Guid Id, string Name, bool UseExistingData = false, Guid? RestoredVersion = null)
{
    public const int DefaultAvatar = 1;
    public int Avatar { get; init; } = DefaultAvatar;
}

public sealed record Settings
{
    public int Version { get; init; } = 1;
    public string Clancy { get; init; } = "";
    public string Game { get; init; } = "";
    public string Console { get; init; } = "series-s";
    public string Monitor { get; init; } = "";
    public string Resolution { get; init; } = "";
    public string Performance { get; init; } = "";
    public bool SplitLighting { get; init; }
    public string ExistingData { get; init; } = "";
    public string Cache { get; init; } = "";
    public string DriveFolder { get; init; } = "";
    public bool DiscordPresence { get; init; }
    public List<Player> Players { get; init; } = [];
}

public sealed class Store(string home, string? localRoot = null)
{
    public const string TitleId = "7952987A";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public string Home { get; } = Path.GetFullPath(home);
    public string LocalRoot { get; } = Path.GetFullPath(localRoot ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GTA VI Launcher"));
    private string SettingsFile => Path.Combine(Home, "config", "settings.json");
    public string Logs => Path.Combine(LocalRoot, "logs");
    public string Assets => Path.Combine(Home, "assets");
    public string BackgroundAssets => Path.Combine(Assets, "backgrounds");
    public string ProfileAssets => Path.Combine(Assets, "profiles");
    public string LauncherIcon => Path.Combine(Assets, "icons", "launcher.ico");
    public string BackupFolder(Player player) => Path.Combine(LocalRoot, "backups", player.Id.ToString("N"));

    public Settings Load()
    {
        RejectLinks(SettingsFile);
        if (!File.Exists(SettingsFile))
            return new();
        var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsFile), Json)
            ?? throw new InvalidDataException("A configuração está vazia.");
        Validate(settings);
        return settings;
    }

    public void Save(Settings settings)
    {
        Validate(settings);
        RejectLinks(SettingsFile);
        RejectLinks(SettingsFile + ".bak");
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        var draft = SettingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(draft, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, settings, Json);
                stream.Flush(true);
            }
            if (File.Exists(SettingsFile))
                File.Replace(draft, SettingsFile, SettingsFile + ".bak");
            else
                File.Move(draft, SettingsFile);
        }
        finally { File.Delete(draft); }
    }

    public Settings UpdateProfile(Guid id, string name, int avatar)
    {
        var settings = Load();
        var index = settings.Players.FindIndex(player => player.Id == id);
        if (index < 0)
            throw new InvalidDataException("O perfil selecionado não está mais disponível.");

        var displayName = name.Trim();
        if (settings.Players.Any(player => player.Id != id &&
            string.Equals(player.Name, displayName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Já existe um perfil com esse nome.");

        settings.Players[index] = settings.Players[index] with { Name = displayName, Avatar = avatar };
        Save(settings);
        return settings;
    }

    private static void Validate(Settings settings)
    {
        if (settings.Version != 1 || settings.Console is not ("series-s" or "series-x") ||
            !Displays.IsValidMonitor(settings.Monitor) || !Displays.IsValidResolution(settings.Resolution) ||
            !Performance.IsValid(settings.Performance) ||
            settings.Players is null || settings.Players.Any(p => p is null || p.Id == Guid.Empty ||
                string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 48 || p.RestoredVersion == Guid.Empty || p.Avatar < 1) ||
            settings.Players.Select(p => p.Id).Distinct().Count() != settings.Players.Count ||
            settings.Players.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.Players.Count ||
            settings.Players.Count(p => p.UseExistingData) > 1)
            throw new InvalidDataException("Configuração inválida. Verifique config/settings.json e o backup settings.json.bak.");
    }

    public string ProfileData(Settings settings, Player player)
    {
        if (player.UseExistingData && player.RestoredVersion is null)
            return Path.IsPathFullyQualified(settings.ExistingData) ? Path.GetFullPath(settings.ExistingData)
                : throw new InvalidDataException("Selecione a pasta do Clancy em Configurações para localizar os saves.");
        var root = Path.Combine(LocalRoot, "profiles", player.Id.ToString("N"));
        return player.RestoredVersion is Guid version ? Path.Combine(root, version.ToString("N")) : Path.Combine(root, "data");
    }

    public static bool Overlap(string first, string second)
    {
        first = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first));
        second = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
        return IsWithin(first, second) || IsWithin(second, first);
    }

    private static bool IsWithin(string parent, string child) =>
        string.Equals(parent, child, StringComparison.OrdinalIgnoreCase) ||
        child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    public static void RejectLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Link ou ponto de montagem em pasta de dados: {current}");
        }
    }
}
