using System.Reflection;
using System.Runtime.InteropServices;

namespace ColonyNX.Core;

public static class ReleaseInfo
{
    public static string Version { get; } = typeof(ReleaseInfo).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public static string Platform => RuntimeInformation.RuntimeIdentifier;
    public const string PortBuild = "4eace76-20261222T052555Z-game";
    public const string PortVersion = "0.20.25";
    public const string Repository = "https://github.com/Lazzarov/Colony-NX";
}
