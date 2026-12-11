namespace Dawntoll.Signaling;

public enum ServerMode { Static, Signal, Game }

public static class ServerModes
{
    public const string ClientPath = "network/mode.txt";

    public static ServerMode Parse(string value) => value.Trim().ToLowerInvariant() switch
    {
        "static" => ServerMode.Static,
        "signal" => ServerMode.Signal,
        "game" => ServerMode.Game,
        _ => throw new ArgumentException($"Unknown server mode: {value}")
    };
}
