using System.Globalization;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace AndroidDeviceExplorer.Vsix;

internal static class VisualStudioCulture
{
    /// <summary>The language of Visual Studio's own interface.</summary>
    public static CultureInfo Get()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return Package.GetGlobalService(typeof(SUIHostLocale)) is IUIHostLocale host
            && ErrorHandler.Succeeded(host.GetUILocale(out var lcid))
                ? CultureInfo.GetCultureInfo((int)lcid)
                : CultureInfo.CurrentUICulture;
    }
}
