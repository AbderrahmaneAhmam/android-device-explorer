using System.Runtime.InteropServices;
using AndroidDeviceExplorer.Core.ViewModels;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;

namespace AndroidDeviceExplorer.Vsix;

[Guid(PackageIds.DeviceExplorerWindow)]
public sealed class DeviceExplorerWindow : ToolWindowPane
{
    public const string Title = "Device Explorer for Android";

    /// <param name="viewModel">Supplied by <see cref="AndroidDeviceExplorerPackage"/>.</param>
    public DeviceExplorerWindow(DeviceListViewModel viewModel)
        : base(null)
    {
        Caption = Title;
        BitmapImageMoniker = KnownMonikers.Phone;
        Content = new DeviceExplorerControl { DataContext = viewModel };
    }
}
