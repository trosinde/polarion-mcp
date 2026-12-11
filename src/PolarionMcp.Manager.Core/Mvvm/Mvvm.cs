using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace PolarionMcp.Manager.Core.Mvvm;

/// <summary>Base of the view models: raises <see cref="PropertyChanged"/> for changed values.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A command that runs an action; <see cref="Refresh"/> re-evaluates <c>CanExecute</c>.</summary>
public class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;

    public virtual void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            execute(parameter);
        }
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// A command that runs a task; it cannot run again while it runs. Exceptions go to
/// <see cref="Failed"/> so that a view model can show them.
/// </summary>
public sealed class AsyncCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private bool _running;

    public AsyncCommand(Func<Task> execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public AsyncCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public event EventHandler<Exception>? Failed;

    /// <summary>Raised after each run, whether it failed or not.</summary>
    public event EventHandler? Completed;

    public bool IsRunning => _running;

    /// <summary>The task of the latest run, for tests.</summary>
    public Task LastRun { get; private set; } = Task.CompletedTask;

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke(parameter) ?? true);

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            LastRun = ExecuteAsync(parameter);
        }
    }

    public async Task ExecuteAsync(object? parameter = null)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _running = true;
        Refresh();
        try
        {
            await _execute(parameter);
        }
        catch (Exception ex) when (Failed is not null)
        {
            Failed.Invoke(this, ex);
        }
        finally
        {
            _running = false;
            Refresh();
            Completed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Runs work on the UI thread; events of the pipe host arrive on worker threads.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Runs the action at once; for tests and for code without a UI thread.</summary>
public sealed class InlineDispatcher : IUiDispatcher
{
    public static readonly InlineDispatcher Instance = new();

    public void Post(Action action) => action();
}
