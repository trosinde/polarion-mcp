using System.ComponentModel;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Tests;

// design add-tray-manager, "Two layers"
public sealed class ManagerMvvmTests
{
    private sealed class Sample : ObservableObject
    {
        private string _name = "";

        public string Name
        {
            get => _name;
            set => Set(ref _name, value);
        }
    }

    [Fact]
    public void Property_change_is_raised_once_per_new_value()
    {
        var vm = new Sample();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Name = "PROJ-X";
        vm.Name = "PROJ-X";
        Assert.Equal(["Name"], raised);
    }

    [Fact]
    public void Command_honours_can_execute()
    {
        var allowed = false;
        var runs = 0;
        var command = new RelayCommand(() => runs++, () => allowed);
        command.Execute(null);
        allowed = true;
        command.Execute(null);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Async_command_does_not_run_twice_and_reports_failures()
    {
        var gate = new TaskCompletionSource();
        var runs = 0;
        var command = new AsyncCommand(async () =>
        {
            runs++;
            await gate.Task;
            throw new InvalidOperationException("boom");
        });
        Exception? failure = null;
        command.Failed += (_, e) => failure = e;
        command.Execute(null);
        Assert.False(command.CanExecute(null));
        command.Execute(null);
        gate.SetResult();
        await command.LastRun;
        Assert.Equal(1, runs);
        Assert.Equal("boom", failure?.Message);
        Assert.True(command.CanExecute(null));
    }
}
