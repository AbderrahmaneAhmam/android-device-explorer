using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AndroidDeviceExplorer.Core.ViewModels;

namespace AndroidDeviceExplorer.Vsix;

public partial class DeviceExplorerControl : UserControl
{
    public DeviceExplorerControl() => InitializeComponent();

    private FileExplorerViewModel Files => ((DeviceListViewModel)DataContext).Files;

    // SelectedItems is always the same object, so the button can't notice the change by itself.
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => Files.CopyToPcCommand.Refresh();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            Files.OpenCommand.Execute(((ListViewItem)sender).DataContext);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Return)
        {
            Files.OpenCommand.Execute(FileList.SelectedItems);
            e.Handled = true;
        }
        else if (e.Key is Key.F2)
        {
            Files.RenameCommand.Execute(FileList.SelectedItems);
            e.Handled = true;
        }
        else if (e.Key is Key.Delete)
        {
            Files.DeleteCommand.Execute(FileList.SelectedItems);
            e.Handled = true;
        }
        else if (e.Key is Key.Back)
        {
            Files.UpCommand.Execute(null);
            e.Handled = true;
        }
    }

    // A right-click on empty space is about the folder, not about rows selected earlier.
    private void OnRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(FileList, (DependencyObject)e.OriginalSource) is null)
        {
            FileList.UnselectAll();
        }
    }

    // The selection may have changed since the menu was last shown.
    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        foreach (var command in new[] { Files.OpenCommand, Files.CopyToPcCommand, Files.CopyPathCommand, Files.RenameCommand, Files.DeleteCommand })
        {
            command.Refresh();
        }
    }

    private void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        var column = (e.OriginalSource as GridViewColumnHeader)?.Column;
        if (column is not null)
        {
            Files.SortBy(
                column == SizeColumn ? FileColumn.Size
                : column == ModifiedColumn ? FileColumn.Modified
                : column == PermissionsColumn ? FileColumn.Permissions
                : FileColumn.Name);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && Files.AddFilesCommand.CanExecute(null)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            _ = Files.AddAsync(paths);
        }
    }
}
