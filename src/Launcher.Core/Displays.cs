using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Launcher.Core;

/// <summary>Um monitor da área de trabalho. <c>Device</c> é o nome do Windows, como <c>\\.\DISPLAY2</c>.</summary>
public sealed record DisplayInfo(string Device, string Name, int Width, int Height, int Hz, bool Primary);

/// <summary>As escolhas de monitor e resolução do launcher, que têm prioridade sobre as do Clancy. Vazio: segue o Clancy.</summary>
public static partial class Displays
{
    public const string Primary = "primary";
    public const string MonitorSize = "monitor";

    // Os tamanhos que o Clancy Launcher oferece.
    public static readonly IReadOnlyList<string> Sizes =
    [
        "3840x2160", "2560x1440", "1920x1080", "1664x936", "1600x900", "1280x720",
        "5120x2160", "3840x1600", "3440x1440", "2560x1080", "5120x1440", "3840x1080"
    ];

    public static bool IsValidMonitor(string? value) =>
        value is "" or Primary || value is not null && DeviceName().IsMatch(value);

    public static bool IsValidResolution(string? value)
    {
        if (value is "" or MonitorSize)
            return true;
        var sides = value?.Split('x');
        return sides is { Length: 2 } && int.TryParse(sides[0], out var width) && int.TryParse(sides[1], out var height) &&
            value == $"{width}x{height}" && Fits(width, height);
    }

    /// <summary>O tamanho do monitor, quando o Clancy o aceita como resolução.</summary>
    public static string? SizeOf(IEnumerable<DisplayInfo> displays, string? monitor)
    {
        var all = displays.ToList();
        var display = all.Find(d => string.Equals(d.Device, monitor, StringComparison.OrdinalIgnoreCase)) ?? all.Find(d => d.Primary);
        return display is not null && Fits(display.Width, display.Height) ? $"{display.Width}x{display.Height}" : null;
    }

    internal static void Apply(IDictionary<string, string?> environment, Settings settings, Func<IReadOnlyList<DisplayInfo>> displays)
    {
        if (settings.Monitor.Length > 0)
            environment["CLANCY_MONITOR"] = settings.Monitor;
        var size = settings.Resolution != MonitorSize ? settings.Resolution :
            SizeOf(displays(), environment.TryGetValue("CLANCY_MONITOR", out var monitor) ? monitor : null);
        if (!string.IsNullOrEmpty(size))
            environment["CLANCY_RESOLUTION"] = size;
    }

    public static IReadOnlyList<DisplayInfo> List()
    {
        var found = new List<DisplayInfo>();
        if (!OperatingSystem.IsWindows())
            return found;
        for (var i = 0; i < 16; i++)
        {
            var output = Sized(DeviceSize);
            if (!EnumDisplayDevices(null, i, output, 0))
                break;
            var state = BitConverter.ToInt32(output, DeviceState);
            if ((state & AttachedToDesktop) == 0)
                continue;
            var device = Text(output, 4, 32);
            var mode = new byte[ModeSize];
            BitConverter.GetBytes((ushort)ModeSize).CopyTo(mode, 68);
            if (!EnumDisplaySettings(device, CurrentMode, mode))
                continue;
            var screen = Sized(DeviceSize);
            var name = EnumDisplayDevices(device, 0, screen, 0) ? Text(screen, 68, 128) : "";
            found.Add(new(device, name, BitConverter.ToInt32(mode, 172), BitConverter.ToInt32(mode, 176),
                BitConverter.ToInt32(mode, 184), (state & PrimaryDevice) != 0));
        }
        return found;
    }

    private static bool Fits(int width, int height) =>
        width is >= 1280 and <= 7680 && height is >= 720 and <= 4320 && width % 2 == 0 && height % 2 == 0;

    // DISPLAY_DEVICEW e DEVMODEW, lidos pela posição dos campos.
    private const int DeviceSize = 840, DeviceState = 324, AttachedToDesktop = 1, PrimaryDevice = 4;
    private const int ModeSize = 220, CurrentMode = -1;

    private static byte[] Sized(int size)
    {
        var buffer = new byte[size];
        BitConverter.GetBytes(size).CopyTo(buffer, 0);
        return buffer;
    }

    private static string Text(byte[] buffer, int offset, int length) =>
        Encoding.Unicode.GetString(buffer, offset, length * 2).Split('\0')[0].Trim();

    [GeneratedRegex(@"\A\\\\\.\\DISPLAY[0-9]{1,3}\z")]
    private static partial Regex DeviceName();

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, int index, [In, Out] byte[] output, int flags);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int mode, [In, Out] byte[] settings);
}
