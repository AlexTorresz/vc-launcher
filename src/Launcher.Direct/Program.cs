using System.Diagnostics;
using System.IO;
using System.Windows;
using Launcher.Core;

namespace Launcher.Direct;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var store = new Store(AppContext.BaseDirectory);
        try
        {
            if (args.Length != 2 || args[0] != "--profile" || !Guid.TryParseExact(args[1], "N", out var player))
            {
                if (MessageBox.Show("Abra o launcher para selecionar um perfil ou criar seu atalho individual.",
                    "GTA VI", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK)
                    Process.Start(new ProcessStartInfo(Path.Combine(store.Home, "GTA VI Launcher.exe")) { UseShellExecute = true });
                return;
            }
            var result = new Clancy(store).RunAsync(player).GetAwaiter().GetResult();
            if (result.ExitCode != 0 || result.BackupError is not null || result.DriveError is not null || result.HistoryError is not null)
                MessageBox.Show(result.Summary, "GTA VI", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "GTA VI", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
