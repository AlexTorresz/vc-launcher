using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Launcher.Core;

/// <summary>O motor nativo do Clancy 3: um programa em <c>bin\native</c>, preparado pelo Clancy Launcher.</summary>
internal static class NativeEngine
{
    public const string ProgramName = "clancy-game.exe";

    public static string ProgramFor(string runtime) =>
        Path.Combine(Path.GetDirectoryName(runtime)!, "native", ProgramName);

    // O Clancy refaz a preparação após uma atualização, e um programa antigo não pode abrir com os arquivos novos.
    public static void RequireReady(string program, string game, string? version)
    {
        var folder = Path.GetDirectoryName(program)!;
        var ready = Path.Combine(folder, "ready.txt");
        if (!File.Exists(program) || !File.Exists(Path.Combine(folder, "render.pack")) || !File.Exists(ready) ||
            File.Exists(Path.Combine(folder, "render.pack.damaged")) ||
            !Matches(File.ReadAllText(ready), folder, game, version))
            throw new IOException("O motor nativo do Clancy ainda não está preparado para esta versão. Abra o Clancy Launcher, " +
                "clique em Jogar uma vez para concluir a preparação e tente novamente. Se preferir, escolha o motor Normal no Clancy Launcher.");
    }

    // ready.txt: "versão dll preparador jogo<TAB>placa", cada arquivo como "tamanho-data". A placa só o Clancy confere.
    private static bool Matches(string text, string folder, string game, string? version)
    {
        var kept = text.Split('\t')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (kept.Length != 4)
            return true; // Formato de outra versão do Clancy: sem como comparar.
        return (version is null || kept[0] == version) &&
            kept[1] == Stamp(Path.Combine(folder, "clancy_native.dll")) &&
            kept[2] == Stamp(Path.Combine(folder, "clancy-native.exe")) && kept[3] == Stamp(game);
    }

    internal static string Stamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? $"{file.Length}-{new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeSeconds()}" : "0-0";
    }

    // Pelo menu F1, o jogo pode se reabrir: o processo novo começa antes de o anterior terminar.
    public static async Task<int> WaitForExitAsync(Process process, string program)
    {
        await process.WaitForExitAsync();
        var code = process.ExitCode;
        while (FindRunning(program, process.Id) is { } next)
        {
            using (next)
            {
                try
                {
                    _ = next.SafeHandle; // Mantém o código de saída disponível.
                    await next.WaitForExitAsync();
                    code = next.ExitCode;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { code = 0; }
            }
        }
        return code;
    }

    private static Process? FindRunning(string program, int ended)
    {
        Process? found = null;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program))
            .Concat(Process.GetProcessesByName(ProgramName)))
        {
            if (found is null && process.Id != ended && Runs(process, program))
                found = process;
            else
                process.Dispose();
        }
        return found;
    }

    /// <summary>O motivo que o motor nativo grava no log quando não consegue abrir o jogo.</summary>
    public static string? FailureIn(string log)
    {
        const string failure = "the game cannot start: ";
        try
        {
            var line = File.ReadLines(log).LastOrDefault(line => line.Contains(failure, StringComparison.Ordinal));
            if (line is null)
                return null;
            var reason = Regex.Replace(line[(line.IndexOf(failure, StringComparison.Ordinal) + failure.Length)..], @"\x1b\[[0-9;]*m", "").Trim();
            return reason.Length > 300 ? reason[..300] + "…" : reason;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Runs(Process process, string program)
    {
        try
        {
            return !process.HasExited &&
                string.Equals(process.MainModule?.FileName, program, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return false; }
    }
}
