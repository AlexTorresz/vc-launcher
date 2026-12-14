using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;

namespace Launcher.Desktop;

internal sealed record AvatarOption(int Number, BitmapImage Photo)
{
    public string Label => $"Foto {Number}";
}

internal static class LauncherArtwork
{
    public static BitmapImage? LoadFile(string path, int width)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Decode(stream, width);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public static BitmapFrame? LoadIcon(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.MaxBy(image => image.PixelWidth);
            frame?.Freeze();
            return frame;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or NotSupportedException)
        {
            return null;
        }
    }

    public static BitmapImage? Decode(Stream stream, int width)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = width;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public static string AvatarFile(string folder, int number) =>
        Path.Combine(folder, FormattableString.Invariant($"pfp-{number}.png"));

    public static (string Path, BitmapImage Image)? LoadNextBackground(string folder, string? currentPath)
    {
        const string prefix = "background";
        var backgrounds = new List<(int Number, string Path)>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "background*.png"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                    number > 0)
                    backgrounds.Add((number, path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var paths = backgrounds.OrderBy(item => item.Number).ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Path).ToArray();
        var currentIndex = Array.FindIndex(paths, path => string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase));
        for (var offset = 1; offset <= paths.Length; offset++)
        {
            var index = (currentIndex + offset) % paths.Length;
            if (index == currentIndex)
                break;
            var path = paths[index];
            if (LoadFile(path, 1920) is { } image)
                return (path, image);
        }
        return null;
    }

    public static IReadOnlyList<AvatarOption> ListAvatars(string folder)
    {
        var options = new List<AvatarOption>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "pfp-*.png"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.Length <= 4 || !int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var number) || number < 1 ||
                    !string.Equals(path, AvatarFile(folder, number), StringComparison.OrdinalIgnoreCase))
                    continue;
                if (LoadFile(path, 128) is { } photo)
                    options.Add(new(number, photo));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return options.OrderBy(option => option.Number).ToArray();
    }
}
