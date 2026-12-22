using System.Text.Json.Serialization;

namespace ColonyNX.Core;

public sealed class BuildProfile
{
    public string GameDirectory { get; set; } = "";
    public string OutputZip { get; set; } = "";
    public string Language { get; set; } = "en";
    public string UpdateChannel { get; set; } = "beta";
    public bool CheckOnStartup { get; set; }
    public string? LastPortBuild { get; set; }
    public string? LastPackageVersion { get; set; }
    public GameVersionSnapshot? LastGame { get; set; }
    public DateTimeOffset? LastBuildUtc { get; set; }

    [JsonIgnore]
    public bool HasGameDirectory => !string.IsNullOrWhiteSpace(GameDirectory);
}

public sealed record GameVersionSnapshot(string Version, string ExecutableSha256, long ExecutableSize, DateTimeOffset CapturedUtc,
    string? AssemblySha256 = null);

public enum GameUpdateState
{
    Missing,
    Initial,
    Unchanged,
    NewBuildDetected,
    PortChanged,
    Unsupported
}

public sealed record GameUpdateResult(GameUpdateState State, GameVersionSnapshot? Current, string Message)
{
    public bool CanBuild => State is GameUpdateState.Initial or GameUpdateState.Unchanged or GameUpdateState.NewBuildDetected or GameUpdateState.PortChanged;
}
