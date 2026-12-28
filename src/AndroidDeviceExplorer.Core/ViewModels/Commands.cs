using System;
using System.Threading.Tasks;
using System.Windows.Input;

namespace AndroidDeviceExplorer.Core.ViewModels;

/// <summary>A button's action. Failures go to one handler instead of crashing Visual Studio.</summary>
public sealed class UiCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool> _canExecute;
    private readonly Action<Exception> _onError;

    public UiCommand(Func<object?, Task> execute, Func<object?, bool> canExecute, Action<Exception> onError)
    {
        _execute = execute;
        _canExecute = canExecute;
        _onError = onError;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute(parameter);

    public async void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            await ExecuteAsync(parameter);
        }
    }

    public async Task ExecuteAsync(object? parameter = null)
    {
        try
        {
            await _execute(parameter);
        }
        catch (OperationCanceledException)
        {
            // The user cancelled, or moved on.
        }
        catch (Exception e)
        {
            _onError(e);
        }
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
