namespace Launcher.Core;

/// <summary>Os modos de desempenho do launcher, só para o motor nativo do Clancy. Vazio: segue o Clancy.</summary>
public static class Performance
{
    public const string Balanced = "balanced";
    public const string Maximum = "max";

    // Depois de uma queda grande de FPS, o Clancy anota em card-by-copies.txt que a placa deve receber os dados por cópias, o que custa
    // processador e não ajuda quando a causa é memória da placa cheia. O 3.1.12 ainda suspende a placa ao abrir assim (corrigido no 3.1.13).
    private const string CopiesFailVersion = "3.1.12";

    public static bool IsValid(string? value) => value is "" or Balanced or Maximum;

    internal static void Apply(IDictionary<string, string?> environment, Settings settings, string? clancyVersion)
    {
        if (clancyVersion == CopiesFailVersion || settings.Performance.Length > 0)
            environment.TryAdd("CLANCY_NATIVE_RENDER_GPU_UPLOAD", "1");
        if (settings.Performance.Length == 0)
            return;
        var maximum = settings.Performance == Maximum;
        environment["CLANCY_CROWD_DENSITY"] = environment["CLANCY_TRAFFIC_DENSITY"] = maximum ? "50%" : "75%";
        environment["CLANCY_DRAW_DISTANCE"] = maximum ? "40%" : "60%";
        // Texturas vão para a memória do PC antes de a da placa encher.
        environment["CLANCY_RRB"] = "1";
        if (maximum)
            environment["CLANCY_RAY_TRACING"] = "off";
    }
}
