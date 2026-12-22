using System.Reflection;
using System.Runtime.InteropServices;

namespace ColonyNX.Core;

public static class ReleaseInfo
{
    public static string Version { get; } = typeof(ReleaseInfo).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public static string Platform => RuntimeInformation.RuntimeIdentifier;
    public const string PortBuild = "1cd007f-20261222T081251Z-game";
    public const string PortVersion = "0.20.26";
    public const string Repository = "https://github.com/Lazzarov/Colony-NX";
}
