using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AndroidDeviceExplorer.Core.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            RaiseChanged(name);
        }
    }

    protected void RaiseChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
