using System.Linq;

namespace AndroidDeviceExplorer.Core.Adb;

/// <summary>The only place where shell command lines are built. Values travel as arguments, never inside a script.</summary>
public static class ShellCommand
{
    /// <summary>Quotes one value for the device's shell.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>Runs a constant script that reads its values as $1, $2 and so on, optionally as an app.</summary>
    public static string Script(string? package, string script, params string[] arguments) =>
        (package is null ? string.Empty : $"run-as {Quote(package)} ")
        + $"sh -c {Quote(script)} sh"
        + string.Concat(arguments.Select(argument => " " + Quote(argument)));
}
