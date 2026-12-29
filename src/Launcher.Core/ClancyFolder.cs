namespace Launcher.Core;

/// <summary>O que o launcher usa de uma instalação do Clancy, encontrado a partir da pasta raiz.</summary>
public sealed record ClancyFolder(string Root, string Executable, string Data, string Cache)
{
    /// <summary>Aceita a pasta raiz, a pasta <c>bin</c> ou um dos executáveis. Nulo quando não há Clancy ali.</summary>
    public static ClancyFolder? Find(string? path)
    {
        path = path?.Trim().Trim('"') ?? "";
        if (!Path.IsPathFullyQualified(path))
            return null;
        string root;
        if (Clancy.IsInstallSelection(path))
            root = Clancy.PackageRoot(path);
        else
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (string.Equals(Path.GetFileName(root), "bin", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(root, Clancy.RuntimeName)))
                root = Path.GetDirectoryName(root)!;
        }
        var executable = new[] { Path.Combine(root, Clancy.LauncherName), Path.Combine(root, "bin", Clancy.RuntimeName),
            Path.Combine(root, Clancy.RuntimeName) }.FirstOrDefault(File.Exists);
        if (executable is null)
            return null;
        var options = ReadOptions(Path.Combine(root, "launcher.ini"));
        return new(root, executable, Chosen(options, root, "data"), Chosen(options, root, "cache"));
    }

    /// <summary>Mantém pastas próprias já configuradas para esta mesma instalação, para não trocar os saves em uso.</summary>
    public ClancyFolder Keeping(Settings settings)
    {
        if (!Path.IsPathFullyQualified(settings.Clancy) ||
            !string.Equals(Clancy.PackageRoot(settings.Clancy), Root, StringComparison.OrdinalIgnoreCase))
            return this;
        return this with
        {
            Data = Directory.Exists(settings.ExistingData) ? settings.ExistingData : Data,
            Cache = Directory.Exists(settings.Cache) ? settings.Cache : Cache
        };
    }

    // O Clancy Launcher permite mover as duas pastas (data_dir e cache_dir).
    private static string Chosen(Dictionary<string, string> options, string root, string name) =>
        options.GetValueOrDefault(name + "_dir") is { } chosen && Path.IsPathFullyQualified(chosen)
            ? Path.TrimEndingDirectorySeparator(chosen) : Path.Combine(root, name);

    private static Dictionary<string, string> ReadOptions(string file)
    {
        var options = new Dictionary<string, string>();
        try
        {
            foreach (var line in File.ReadLines(file))
                if (line.Split('=', 2) is [var key, var value])
                    options[key.Trim()] = value.Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return options;
    }
}
