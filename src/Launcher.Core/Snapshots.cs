using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Launcher.Core;

public sealed record SnapshotManifest(Guid PlayerId, Dictionary<string, string> Files);
public sealed record LocalSnapshot(string Path, DateTime LastWriteTime);
public sealed record SnapshotComparison(string LocalSha256, string CopySha256)
{
    public bool Matches => string.Equals(LocalSha256, CopySha256, StringComparison.Ordinal);
}

public sealed record SaveSource(string Title, int Files, long Bytes, DateTime LastWriteTime);

public sealed record ImportResult(Settings Settings, SaveSource Source);

public sealed class Snapshots(Store store)
{
    private const string ManifestName = "manifest.json";
    private static readonly string[] Trees = ["saves", "storage"];
    private const long MaxExpandedBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxFiles = 20000;

    public IReadOnlyList<LocalSnapshot> ListLocal(Player player)
    {
        var folder = store.BackupFolder(player);
        Store.RejectLinks(folder);
        if (!Directory.Exists(folder))
            return [];

        return new DirectoryInfo(folder).EnumerateFiles("*.zip")
            .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => new LocalSnapshot(file.FullName, file.LastWriteTime))
            .ToArray();
    }

    public string? Create(Settings settings, Player player)
    {
        var title = Path.Combine(store.ProfileData(settings, player), Store.TitleId);
        Store.RejectLinks(title);
        var files = Trees.SelectMany(tree => Walk(Path.Combine(title, tree))).Take(MaxFiles + 1).ToArray();
        if (files.Length == 0)
            return null;
        if (files.Length > MaxFiles)
            throw new IOException("Há arquivos demais nos dados de save.");
        var folder = store.BackupFolder(player);
        Store.RejectLinks(folder);
        Directory.CreateDirectory(folder);
        var archive = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.zip");
        var draft = archive + ".tmp";
        try
        {
            using (var output = File.Open(draft, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var hashes = new Dictionary<string, string>();
                    long totalBytes = 0;
                    foreach (var file in files)
                    {
                        var name = Path.GetRelativePath(title, file).Replace('\\', '/');
                        using var source = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                        totalBytes = checked(totalBytes + source.Length);
                        if (totalBytes > MaxExpandedBytes)
                            throw new IOException("Os dados do perfil excedem o limite de 4 GB por backup.");
                        using var entry = zip.CreateEntry(name).Open();
                        hashes.Add(name, CopyAndHash(source, entry, source.Length));
                    }
                    using var manifest = zip.CreateEntry(ManifestName).Open();
                    JsonSerializer.Serialize(manifest, new SnapshotManifest(player.Id, hashes));
                }
                output.Flush(true);
            }
            var newManifest = Read(draft, player.Id, null);
            var previous = Directory.EnumerateFiles(folder, "*.zip").OrderDescending().FirstOrDefault();
            if (previous is not null)
            {
                try
                {
                    var oldManifest = Read(previous, player.Id, null);
                    if (oldManifest.Files.Count == newManifest.Files.Count &&
                        newManifest.Files.All(pair => oldManifest.Files.TryGetValue(pair.Key, out var hash) && hash == pair.Value))
                        return previous;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException) { }
            }
            File.Move(draft, archive);
            return archive;
        }
        finally { File.Delete(draft); }
    }

    public int Export(Settings settings, Player player)
    {
        if (string.IsNullOrWhiteSpace(settings.DriveFolder))
            return 0;
        var cloud = DriveDestination(settings, player);
        if (!Directory.Exists(settings.DriveFolder))
            throw new IOException("A pasta escolhida do Drive está indisponível. Os backups locais podem ser enviados depois.");
        if (settings.Players.Any(p => Store.Overlap(cloud, store.ProfileData(settings, p))) ||
            Store.Overlap(cloud, store.LocalRoot) ||
            Store.Overlap(cloud, settings.Cache) || Store.Overlap(cloud, Path.GetDirectoryName(settings.Game)!) ||
            Store.Overlap(cloud, Clancy.PackageRoot(settings.Clancy)))
            throw new IOException("Escolha uma pasta do Drive separada do Clancy, do jogo e dos dados locais.");
        var backupRoot = Path.GetDirectoryName(cloud)!;
        foreach (var subfolder in new[] { backupRoot, cloud })
        {
            if (Directory.Exists(subfolder) &&
                (File.GetAttributes(subfolder) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A pasta interna de backup do Drive é um link. Selecione outro destino.");
            Directory.CreateDirectory(subfolder);
        }
        var local = store.BackupFolder(player);
        if (!Directory.Exists(local))
            return 0;
        Store.RejectLinks(local);
        var exported = 0;
        var failures = new List<string>();
        foreach (var archive in Directory.EnumerateFiles(local, "*.zip").OrderDescending())
        {
            try
            {
                Store.RejectLinks(archive);
                Read(archive, player.Id, null);
                CopyToDrive(archive, Path.Combine(cloud, Path.GetFileName(archive)));
                exported++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                failures.Add($"{Path.GetFileName(archive)}: {ex.Message}");
            }
        }
        if (failures.Count > 0)
            throw new InvalidDataException($"{exported} cópia(s) verificadas, {failures.Count} pendente(s). {failures[0]}");
        return exported;
    }

    private static void CopyToDrive(string archive, string target)
    {
        if (!File.Exists(target))
        {
            var draft = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var source = File.OpenRead(archive))
                using (var destination = File.Open(draft, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    source.CopyTo(destination);
                    destination.Flush(true);
                }
                VerifyCopy(archive, draft);
                File.Move(draft, target);
            }
            finally { File.Delete(draft); }
        }
        VerifyCopy(archive, target);
    }

    public Settings Restore(Settings settings, Player player, string archive) =>
        Restore(settings, player, archive, null);

    public Settings Restore(Settings settings, Player player, string archive, string? expectedSha256)
    {
        var restoredPlayer = player with { RestoredVersion = Guid.NewGuid() };
        var destination = store.ProfileData(settings, restoredPlayer);
        var title = Path.Combine(destination, Store.TitleId);
        Store.RejectLinks(title);
        if (Directory.Exists(destination))
            throw new IOException("O destino de restauração já existe.");
        Directory.CreateDirectory(title);
        Read(archive, player.Id, title, expectedSha256);
        CopyPreferences(Path.Combine(store.ProfileData(settings, player), Store.TitleId), title);
        var updated = settings with { Players = settings.Players.Select(p => p.Id == player.Id ? restoredPlayer : p).ToList() };
        store.Save(updated);
        return updated;
    }

    public static string ResolveSaveSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new InvalidDataException("Selecione uma pasta de saves.");
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var candidates = new List<string> { Path.Combine(folder, Store.TitleId), folder };
        if (Trees.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase))
            candidates.Add(Path.GetDirectoryName(folder)!);
        return candidates.Find(title => Directory.Exists(Path.Combine(title, "saves"))) ??
            throw new InvalidDataException("Não encontrei saves nessa pasta. Selecione a pasta data do Clancy (a que contém 7952987A\\saves), a pasta 7952987A ou a pasta saves.");
    }

    public SaveSource InspectSaveSource(string path)
    {
        var title = ResolveSaveSource(path);
        Store.RejectLinks(title);
        var files = Trees.SelectMany(tree => Walk(Path.Combine(title, tree))).Take(MaxFiles + 1).ToArray();
        if (files.Length > MaxFiles)
            throw new IOException("Há arquivos demais nos dados de save.");
        var saves = Path.Combine(title, "saves") + Path.DirectorySeparatorChar;
        if (!files.Any(file => file.StartsWith(saves, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("A pasta saves está vazia. Não há nada para importar.");
        var details = files.Select(file => new FileInfo(file)).ToArray();
        var bytes = details.Sum(file => file.Length);
        if (bytes > MaxExpandedBytes)
            throw new IOException("Os saves excedem o limite de 4 GB.");
        return new(title, files.Length, bytes, details.Max(file => file.LastWriteTime));
    }

    /// <summary>Copia os saves de outra pasta para uma nova e só ativa a cópia depois de conferir o SHA-256.</summary>
    public ImportResult Import(Settings settings, Player player, string source)
    {
        var origin = InspectSaveSource(source);
        var current = Path.Combine(store.ProfileData(settings, player), Store.TitleId);
        var importedPlayer = player with { RestoredVersion = Guid.NewGuid() };
        var destination = store.ProfileData(settings, importedPlayer);
        if (Store.Overlap(origin.Title, current) || Store.Overlap(origin.Title, destination))
            throw new InvalidDataException("A pasta escolhida já é a de saves ativos deste perfil. Selecione a pasta usada pelo Clancy.");
        Store.RejectLinks(destination);
        if (Directory.Exists(destination))
            throw new IOException("O destino da importação já existe.");
        Create(settings, player);
        var title = Path.Combine(destination, Store.TitleId);
        try
        {
            Directory.CreateDirectory(title);
            var hashes = new Dictionary<string, string>();
            long total = 0;
            foreach (var file in Trees.SelectMany(tree => Walk(Path.Combine(origin.Title, tree))))
            {
                var name = Path.GetRelativePath(origin.Title, file).Replace('\\', '/');
                var parts = name.Split('/');
                if (parts.Length < 2 || parts.Any(UnsafePart) || hashes.ContainsKey(name))
                    throw new InvalidDataException("A pasta contém um nome de arquivo que não pode ser importado.");
                using var input = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                total = checked(total + input.Length);
                if (hashes.Count >= MaxFiles || total > MaxExpandedBytes)
                    throw new IOException("Os saves excedem o limite de importação.");
                using var output = (FileStream)OpenNew(title, parts);
                hashes.Add(name, CopyAndHash(input, output, input.Length));
                output.Flush(true);
            }
            foreach (var (name, hash) in hashes)
                if (!string.Equals(Sha256(Path.Combine(title, Path.Combine(name.Split('/')))), hash, StringComparison.Ordinal))
                    throw new InvalidDataException("A cópia importada diverge da origem. Tente novamente.");
            if (hashes.Count != origin.Files)
                throw new InvalidDataException("Os arquivos mudaram durante a importação. Feche o Clancy e tente novamente.");
            CopyPreferences(current, title);
        }
        catch
        {
            try { Directory.Delete(destination, recursive: true); }
            catch (IOException) { }
            throw;
        }
        var updated = settings with { Players = settings.Players.Select(p => p.Id == player.Id ? importedPlayer : p).ToList() };
        store.Save(updated);
        return new(updated, origin);
    }

    public static void CopyPreferences(string sourceTitle, string destinationTitle)
    {
        var ini = Path.Combine(sourceTitle, "settings.ini");
        if (!File.Exists(ini))
            return;
        Store.RejectLinks(ini);
        Directory.CreateDirectory(destinationTitle);
        File.Copy(ini, Path.Combine(destinationTitle, "settings.ini"), overwrite: false);
    }

    public static void VerifyCopy(string local, string copy)
    {
        if (!CompareCopy(local, copy).Matches)
            throw new InvalidDataException("SHA-256 divergente. A cópia não corresponde ao backup local.");
    }

    public SnapshotComparison CompareDownload(Settings settings, Player player, string download)
    {
        var original = Path.Combine(store.BackupFolder(player), Path.GetFileName(download));
        if (Store.Overlap(original, download) || (!string.IsNullOrWhiteSpace(settings.DriveFolder) &&
            Store.Overlap(settings.DriveFolder, download)))
            throw new IOException("Baixe o ZIP pelo Drive web para a pasta Downloads e selecione o arquivo baixado.");
        Store.RejectLinks(original);
        Store.RejectLinks(download);
        return CompareCopy(original, download);
    }

    public static string Sha256(string archive)
    {
        using var input = File.OpenRead(archive);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static SnapshotComparison CompareCopy(string local, string copy)
    {
        using var original = File.OpenRead(local);
        using var candidate = File.OpenRead(copy);
        return new(Convert.ToHexString(SHA256.HashData(original)), Convert.ToHexString(SHA256.HashData(candidate)));
    }

    private static IEnumerable<string> Walk(string directory)
    {
        Store.RejectLinks(directory);
        if (!Directory.Exists(directory))
            yield break;
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            Store.RejectLinks(file);
            yield return file;
        }
        foreach (var subdirectory in Directory.EnumerateDirectories(directory))
            foreach (var file in Walk(subdirectory))
                yield return file;
    }

    public static string DriveDestination(Settings settings, Player player) =>
        Path.Combine(Path.GetFullPath(settings.DriveFolder), "GTA VI Saves", player.Id.ToString("N"));

    private static SnapshotManifest Read(string archive, Guid playerId, string? destination, string? expectedSha256 = null)
    {
        using var file = File.OpenRead(archive);
        if (expectedSha256 is not null)
        {
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(file)), expectedSha256, StringComparison.Ordinal))
                throw new InvalidDataException("SHA-256 divergente. O ZIP mudou após a seleção.");
            file.Position = 0;
        }
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count is < 2 or > MaxFiles + 1)
            throw new InvalidDataException("Número de arquivos inválido.");
        var manifestEntry = zip.GetEntry(ManifestName);
        if (manifestEntry is null || manifestEntry.Length > 8 * 1024 * 1024)
            throw new InvalidDataException("Manifesto de integridade ausente ou inválido.");
        using var metadata = manifestEntry.Open();
        var manifest = JsonSerializer.Deserialize<SnapshotManifest>(metadata);
        if (manifest?.PlayerId != playerId || manifest.Files is null || manifest.Files.Count != zip.Entries.Count - 1)
            throw new InvalidDataException("Este backup pertence a outro perfil ou está incompleto.");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            if (name == ManifestName && ReferenceEquals(entry, manifestEntry))
                continue;
            var parts = name.Split('/');
            if (parts.Length < 2 || !Trees.Contains(parts[0]) || parts.Any(UnsafePart) ||
                !names.Add(name) || !manifest.Files.TryGetValue(name, out var expected))
                throw new InvalidDataException("O backup contém um caminho inesperado ou duplicado.");
            totalBytes = checked(totalBytes + entry.Length);
            if (totalBytes > MaxExpandedBytes)
                throw new InvalidDataException("O backup excede o limite de restauração.");
            using var input = entry.Open();
            using var target = destination is null ? Stream.Null : OpenNew(destination, parts);
            if (!string.Equals(expected, CopyAndHash(input, target, entry.Length), StringComparison.Ordinal))
                throw new InvalidDataException("O backup contém um arquivo danificado.");
            if (target is FileStream restored)
                restored.Flush(true);
        }
        return manifest;
    }

    private static bool UnsafePart(string part) =>
        part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
        part.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || part.Any(char.IsControl) ||
        DeviceNames.Contains(part.Split('.')[0]);

    private static readonly HashSet<string> DeviceNames = new(
        new[] { "CON", "PRN", "AUX", "NUL" }.Concat(
            "123456789¹²³".SelectMany(number => new[] { $"COM{number}", $"LPT{number}" })),
        StringComparer.OrdinalIgnoreCase);

    private static Stream OpenNew(string root, string[] parts)
    {
        var path = Path.Combine(root, Path.Combine(parts));
        Store.RejectLinks(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    private static string CopyAndHash(Stream source, Stream destination, long expectedLength)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes = new byte[64 * 1024];
        long length = 0;
        int read;
        while ((read = source.Read(bytes)) != 0)
        {
            length += read;
            if (length > expectedLength)
                throw new InvalidDataException("O comprimento do arquivo é maior que o declarado.");
            hash.AppendData(bytes.AsSpan(0, read));
            destination.Write(bytes, 0, read);
        }
        if (length != expectedLength)
            throw new InvalidDataException("O arquivo está incompleto.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
