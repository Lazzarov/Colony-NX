namespace ColonyNX.Core;

public static class SupportedGame
{
    public const string Version = "1.7.5021 rev1365";
    public const long ExecutableSize = 208384;
    public const string ExecutableSha256 = "05408d85f2650134eef5d9dda1dbd5567199960046b12e9b3a542c90800e1fc3";

    public static bool Matches(GameVersionSnapshot snapshot) =>
        string.Equals(snapshot.Version, Version, StringComparison.Ordinal) &&
        snapshot.ExecutableSize == ExecutableSize &&
        string.Equals(snapshot.ExecutableSha256, ExecutableSha256, StringComparison.OrdinalIgnoreCase);
}
