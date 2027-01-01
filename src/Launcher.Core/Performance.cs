namespace Launcher.Core;

/// <summary>Os modos de desempenho do launcher, só para o motor nativo do Clancy. Vazio: segue o Clancy.</summary>
public static class Performance
{
    public const string Balanced = "balanced";
    public const string Maximum = "max";
    public const string Extreme = "extreme";

    // Depois de uma queda grande de FPS, o Clancy anota em card-by-copies.txt que a placa deve receber os dados por cópias, o que custa
    // processador e não ajuda quando a causa é memória da placa cheia. O 3.1.12 ainda suspende a placa ao abrir assim (corrigido no 3.1.13).
    private const string CopiesFailVersion = "3.1.12";

    public static bool IsValid(string? value) => value is "" or Balanced or Maximum or Extreme;

    internal static void Apply(IDictionary<string, string?> environment, Settings settings, string? clancyVersion)
    {
        if (clancyVersion == CopiesFailVersion || settings.Performance.Length > 0)
            environment.TryAdd("CLANCY_NATIVE_RENDER_GPU_UPLOAD", "1");
        // A gravação da iluminação é a tarefa mais longa de cada quadro. Em duas partes, ela usa dois núcleos. O Clancy deixa isso desligado por padrão.
        if (settings.SplitLighting)
            environment["CLANCY_LIGHTING_PARTS"] = "2";
        if (settings.Performance.Length == 0)
            return;
        var (density, distance) = settings.Performance switch
        {
            Extreme => ("25%", "30%"),
            Maximum => ("50%", "40%"),
            _ => ("75%", "60%")
        };
        environment["CLANCY_CROWD_DENSITY"] = environment["CLANCY_TRAFFIC_DENSITY"] = density;
        environment["CLANCY_DRAW_DISTANCE"] = distance;
        // Texturas vão para a memória do PC antes de a da placa encher.
        environment["CLANCY_RRB"] = "1";
        if (settings.Performance != Balanced)
            environment["CLANCY_RAY_TRACING"] = "off";
    }
}
