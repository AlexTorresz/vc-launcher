using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Launcher.Core;
using Microsoft.Win32;

namespace Launcher.Desktop;

public partial class BackupWindow : Window
{
    private readonly bool restore;
    private readonly IReadOnlyList<LocalSnapshot> snapshots;
    private readonly Func<string, SnapshotComparison> compare;
    private bool isBusy;

    public string? Archive { get; private set; }
    public string? ExpectedSha256 { get; private set; }
    public bool? DownloadMatches { get; private set; }

    public BackupWindow(Player player, IReadOnlyList<LocalSnapshot> snapshots, bool restore,
        Func<string, SnapshotComparison> compare)
    {
        InitializeComponent();
        this.restore = restore;
        this.snapshots = snapshots;
        this.compare = compare;
        Title = restore ? "Restaurar backup" : "Verificar cópia baixada";
        Instructions.Text = restore
            ? $"Escolha um ZIP do perfil {player.Name}. A restauração valida os dados antes de ativar a nova pasta. A pasta anterior será preservada."
            : "Baixe o ZIP pelo Google Drive no navegador mantendo o nome original. Selecione-o para comparar o SHA-256 com o backup local.";
        Confirm.Visibility = restore ? Visibility.Visible : Visibility.Collapsed;
        Dismiss.Content = restore ? "Cancelar" : "Fechar";
        BrowseArchive.Content = restore ? "Procurar outro ZIP" : "Selecionar ZIP baixado";
        LocalArchives.Visibility = snapshots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        LocalArchives.ItemsSource = snapshots.Select(snapshot => new FileInfo(snapshot.Path)).ToArray();
        ArchiveInfo.Text = snapshots.Count == 0 ? "Nenhum backup local para este perfil." : "Selecione um ZIP local.";
    }

    private async void Browse(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Filter = "Backup ZIP (*.zip)|*.zip",
            Title = restore ? "Selecionar ZIP para restaurar" : "Selecionar ZIP baixado pelo navegador",
            InitialDirectory = restore
                ? Path.GetDirectoryName(snapshots.FirstOrDefault()?.Path) ?? ""
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
        };
        if (picker.ShowDialog(this) != true)
            return;

        LocalArchives.SelectedIndex = -1;
        if (restore)
        {
            await ReadHash(picker.FileName);
            return;
        }

        DownloadMatches = false;
        await HashWork(picker.FileName, async () =>
        {
            var comparison = await Task.Run(() => compare(picker.FileName));
            DownloadMatches = comparison.Matches;
            ArchiveInfo.Text = $"{Path.GetFileName(picker.FileName)}\nLocal: {comparison.LocalSha256}\nCópia: {comparison.CopySha256}";
            ShowOutcome(comparison.Matches ? "SHA-256 conferido. A cópia baixada corresponde ao backup local." :
                "SHA-256 divergente. A cópia baixada é diferente do backup local.", comparison.Matches);
        });
    }

    private async void ArchiveChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LocalArchives.SelectedItem is FileInfo archive)
            await ReadHash(archive.FullName);
    }

    private Task ReadHash(string path) => HashWork(path, async () =>
    {
        var hash = await Task.Run(() => Snapshots.Sha256(path));
        ArchiveInfo.Text = $"{Path.GetFileName(path)}\nSHA-256: {hash[..16]}…";
        ArchiveInfo.ToolTip = hash;
        Archive = path;
        ExpectedSha256 = hash;
    });

    private async Task HashWork(string path, Func<Task> action)
    {
        isBusy = true;
        Archive = null;
        ExpectedSha256 = null;
        LocalArchives.IsEnabled = BrowseArchive.IsEnabled = Dismiss.IsEnabled = Confirm.IsEnabled = false;
        ArchiveInfo.Text = Path.GetFileName(path);
        ArchiveInfo.ToolTip = null;
        Outcome.Text = "";
        Outcome.Visibility = Visibility.Collapsed;
        HashProgress.Visibility = Visibility.Visible;
        try { await action(); }
        catch (Exception ex) { ShowOutcome(ex.Message, false); }
        finally
        {
            isBusy = false;
            HashProgress.Visibility = Visibility.Collapsed;
            LocalArchives.IsEnabled = BrowseArchive.IsEnabled = Dismiss.IsEnabled = true;
            Confirm.IsEnabled = Archive is not null;
        }
    }

    private void ShowOutcome(string message, bool success)
    {
        Outcome.Text = message;
        Outcome.Visibility = Visibility.Visible;
        Outcome.Foreground = (Brush)FindResource(success ? "StatusSuccessBrush" : "StatusErrorBrush");
    }

    private void ConfirmRestore(object sender, RoutedEventArgs e) => DialogResult = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel |= isBusy;
    }
}
