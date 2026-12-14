using System.Text.Json;

namespace Launcher.Core;

public sealed record PlaySession(DateTimeOffset StartedAt, TimeSpan Duration);

public sealed class PlayHistory(Store store)
{
    private string Folder(Guid profileId) => Path.Combine(store.LocalRoot, "play-history", profileId.ToString("N"));

    public IReadOnlyList<PlaySession> Read(Guid profileId)
    {
        var folder = Folder(profileId);
        Store.RejectLinks(folder);
        if (!Directory.Exists(folder))
            return [];

        var sessions = new List<PlaySession>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                Store.RejectLinks(file);
                using var stream = File.OpenRead(file);
                if (JsonSerializer.Deserialize<PlaySession>(stream) is { Duration.Ticks: > 0 } session)
                    sessions.Add(session);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return sessions.OrderByDescending(session => session.StartedAt).ToArray();
    }

    public void Record(Guid profileId, PlaySession session)
    {
        var folder = Folder(profileId);
        Store.RejectLinks(folder);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
        var draft = file + ".tmp";
        try
        {
            using (var stream = new FileStream(draft, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, session);
                stream.Flush(true);
            }
            File.Move(draft, file);
        }
        finally { File.Delete(draft); }
    }
}
