using System;
using System.Linq;

namespace AndroidDeviceExplorer.Core.Projects;

public static class AndroidTarget
{
    /// <summary>
    /// True when any framework in a TargetFramework or TargetFrameworks value is an Android one, e.g. "net10.0-android36.0".
    /// </summary>
    public static bool IsIn(string? targetFrameworks) =>
        targetFrameworks is not null
        && targetFrameworks.Split(';').Any(framework =>
        {
            var platform = framework.Trim().Split('-').ElementAtOrDefault(1);
            return platform?.StartsWith("android", StringComparison.OrdinalIgnoreCase) == true;
        });
}
