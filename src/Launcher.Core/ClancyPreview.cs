using System.Diagnostics;
using System.Text;

namespace Launcher.Core;

internal sealed class ClancyPreview
{
    private static readonly string[] ConfigFiles = ["settings.ini", "menu_style.ini"];
    private readonly Dictionary<string, Dictionary<string, string>> values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> environment = new(StringComparer.OrdinalIgnoreCase);
    private string? console;
    private string? streamBudget;
    private string? nativeProgram;

    public ClancyDisplayOptions DisplayOptions => new(console!, nativeProgram is not null, DisplayOption("RESOLUTION", "resolution"),
        DisplayOption("DISPLAY_MODE", "display_mode"), DisplayOption("UPSCALER", "upscaler"));

    private string? DisplayOption(string variable, string option) =>
        environment.GetValueOrDefault($"CLANCY_{variable}") ??
        values.GetValueOrDefault("settings.ini")?.GetValueOrDefault(option) ??
        values.GetValueOrDefault("menu_style.ini")?.GetValueOrDefault(option);

    public static ClancyPreview? Read(string runtime, string root)
    {
        var launcher = Path.Combine(root, Clancy.LauncherName);
        if (!File.Exists(launcher))
            return null;

        var probe = new ProcessStartInfo(launcher, "--dry-run")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        using var process = Process.Start(probe) ?? throw new IOException("Não foi possível consultar o launcher do Clancy.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(8000))
        {
            process.Kill();
            throw new IOException("O launcher do Clancy demorou demais para informar as configurações.");
        }
        if (process.ExitCode != 0)
            throw new IOException("Abra o launcher original do Clancy e confira se a pasta do jogo está configurada.");
        var preview = Parse(output.GetAwaiter().GetResult(), runtime);
        _ = error.GetAwaiter().GetResult();
        return preview;
    }

    internal static ClancyPreview Parse(string output, string runtime)
    {
        var preview = new ClancyPreview();
        var prefix = runtime + " run ";
        var native = NativeEngine.ProgramFor(runtime);
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var marker = " --execute --console ";
                var tail = line.LastIndexOf(marker, StringComparison.Ordinal);
                if (tail < 0)
                    continue;
                var options = line[(tail + marker.Length)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (options.Length > 0 && options[0] is "series-s" or "series-x")
                    preview.console = options[0];
                if (options.Length == 3 && options[1] == "--stream-budget" &&
                    int.TryParse(options[2], out var budget) && budget is >= 2000 and <= 16000)
                    preview.streamBudget = options[2];
                continue;
            }
            // Desde o Clancy 3, o motor nativo tem outro programa, que recebe tudo por variáveis de ambiente.
            if (string.Equals(line, native, StringComparison.OrdinalIgnoreCase))
            {
                preview.nativeProgram = native;
                continue;
            }
            if (line.StartsWith("CLANCY_", StringComparison.OrdinalIgnoreCase) && Pair(line) is var (key, value) &&
                key.Length > 7 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                preview.environment[key.ToUpperInvariant()] = value;
                continue;
            }
            foreach (var file in ConfigFiles)
            {
                var marker = $"\\{file}: ";
                var offset = line.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (offset < 0)
                    continue;
                var (name, option) = Pair(line[(offset + marker.Length)..]);
                if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                    break;
                if (!preview.values.TryGetValue(file, out var choices))
                    preview.values[file] = choices = new(StringComparer.OrdinalIgnoreCase);
                choices[name] = option;
                break;
            }
        }
        if (preview.nativeProgram is not null)
            preview.UseNativeOptions();
        if (preview.console is null || !preview.environment.ContainsKey("CLANCY_DATA_DIR"))
            throw new InvalidDataException("O launcher do Clancy não retornou uma prévia de execução reconhecida.");
        return preview;
    }

    // A prévia não mostra HDR e modo de janela como o motor nativo os lê: no settings.ini, com nomes próprios.
    private void UseNativeOptions()
    {
        console = environment.GetValueOrDefault("CLANCY_CONSOLE") is "series-s" or "series-x"
            ? environment["CLANCY_CONSOLE"] : null;
        if (!values.TryGetValue("menu_style.ini", out var menu))
            return;
        if (!values.TryGetValue("settings.ini", out var settings))
            values["settings.ini"] = settings = new(StringComparer.OrdinalIgnoreCase);
        settings["hdr"] = menu.GetValueOrDefault("output") == "1" ? "on" : "off";
        settings["display_mode"] = menu.GetValueOrDefault("display_mode") == "windowed" ? "windowed" : "borderless";
    }

    public void Apply(ProcessStartInfo info, string sourceTitle, bool originalData)
    {
        if (nativeProgram is not null)
        {
            info.FileName = nativeProgram;
            info.WorkingDirectory = Path.GetDirectoryName(nativeProgram)!;
            info.ArgumentList.Clear();
        }
        else
        {
            info.ArgumentList[^1] = console!;
            if (streamBudget is not null)
            {
                info.ArgumentList.Add("--stream-budget");
                info.ArgumentList.Add(streamBudget);
            }
        }
        info.Environment.Remove("CLANCY_DISPLAY_SIZE");
        var files = Resolve(sourceTitle, pendingOnly: originalData);
        if (originalData)
            ApplyOptionsAsEnvironment(info, files);
        foreach (var (key, value) in environment)
        {
            if (key is not ("CLANCY_GAME_DIR" or "CLANCY_DATA_DIR" or "CLANCY_CACHE_DIR" or "CLANCY_PRELOAD"))
                info.Environment[key] = value;
        }
    }

    public void PrepareProfile(string sourceTitle, string destinationTitle)
    {
        Store.RejectLinks(destinationTitle);
        Directory.CreateDirectory(destinationTitle);
        foreach (var (file, choices) in Resolve(sourceTitle, pendingOnly: false))
        {
            var path = Path.Combine(destinationTitle, file);
            var original = ReadLines(path);
            var updated = original.ToList();
            foreach (var (key, value) in choices)
            {
                var existing = updated.FindLastIndex(line => string.Equals(Pair(line).Key, key, StringComparison.OrdinalIgnoreCase));
                if (existing < 0)
                    updated.Add($"{key} = {value}");
                else if (Pair(updated[existing]).Value != value)
                    updated[existing] = $"{key} = {value}";
            }
            if (updated.SequenceEqual(original))
                continue;
            var draft = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(draft, updated);
                File.Move(draft, path, overwrite: true);
            }
            finally { File.Delete(draft); }
        }
    }

    private Dictionary<string, Dictionary<string, string>> Resolve(string source, bool pendingOnly)
    {
        var written = ReadValues(Path.Combine(source, "launcher_written.ini"));
        var files = new Dictionary<string, Dictionary<string, string>>();
        foreach (var (file, choices) in values)
        {
            var current = ReadValues(Path.Combine(source, file));
            var scope = file == "settings.ini" ? "settings" : "menu";
            var updated = pendingOnly ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : current;
            foreach (var (key, value) in choices)
            {
                current.TryGetValue(key, out var currentValue);
                var previous = written.GetValueOrDefault($"{scope}.{key}");
                var untouched = nativeProgram is not null && previous is null && scope == "settings" &&
                    (key, value) is (("hdr", "off") or ("display_mode", "borderless"));
                if (currentValue is not null && (previous == value || previous is null && currentValue == value || untouched))
                {
                    if (!pendingOnly)
                        updated[key] = currentValue;
                }
                else
                {
                    updated[key] = value;
                    // O motor nativo lê primeiro a sua própria linha de VSync, quando ela existe.
                    if (nativeProgram is not null && key == "vsync" && current.ContainsKey("sync_interval"))
                        updated["sync_interval"] = value == "on" ? "1" : "default";
                }
            }
            files[file] = updated;
        }
        return files;
    }

    private void ApplyOptionsAsEnvironment(ProcessStartInfo info, Dictionary<string, Dictionary<string, string>> files)
    {
        var names = new Dictionary<string, string>
        {
            ["language"] = "LANGUAGE", ["resolution"] = "RESOLUTION", ["frame_rate"] = "FRAME_RATE",
            ["upscaler"] = "UPSCALER", ["upscaler_sharpening"] = "SHARPENING",
            ["frame_generation"] = "FRAME_GENERATION", ["frame_generator"] = "FRAME_GENERATOR",
            ["exposure"] = "EXPOSURE", ["texture_detail"] = "TEXTURE_DETAIL", ["first_person"] = "FIRST_PERSON",
            ["output"] = "HDR", ["hdr"] = "HDR", ["display_mode"] = "DISPLAY_MODE", ["fg_backend"] = "FG_BACKEND",
            ["prompts"] = "PROMPTS", ["controls"] = "CONTROLS", ["ds_triggers"] = "DS_TRIGGERS",
            ["perf_overlay"] = "PERF_OVERLAY"
        };
        foreach (var (file, key, value) in files.SelectMany(entry => entry.Value.Select(option => (entry.Key, option.Key, option.Value))))
        {
            if (nativeProgram is not null && file == "menu_style.ini" && key is ("output" or "display_mode"))
                continue;
            if (key == "upscaler_mode")
            {
                var scale = value switch
                {
                    "native" => "1", "ultra quality" => "0.77", "quality" => "0.667",
                    "balanced" => "0.58", "performance" => "0.5", "ultra performance" => "0.333", _ => null
                };
                if (scale is not null)
                    info.Environment["CLANCY_UPSCALER_SCALE"] = scale;
            }
            else if (names.TryGetValue(key, out var variable))
            {
                var actual = value != "default" ? value : key switch
                {
                    "exposure" or "upscaler_sharpening" => "0", _ => null
                };
                if (actual is not null)
                    info.Environment[$"CLANCY_{variable}"] = actual;
            }
        }
    }

    private static string[] ReadLines(string path)
    {
        Store.RejectLinks(path);
        return File.Exists(path) ? File.ReadAllLines(path) : [];
    }

    private static Dictionary<string, string> ReadValues(string path)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in ReadLines(path))
        {
            var (key, value) = Pair(line);
            if (key.Length > 0 && key[0] is not (';' or '#'))
                fields[key] = value;
        }
        return fields;
    }

    private static (string Key, string Value) Pair(string line)
    {
        var at = line.IndexOf('=');
        return at < 0 ? ("", "") : (line[..at].Trim(), line[(at + 1)..].Trim());
    }
}
