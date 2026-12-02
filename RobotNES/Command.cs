using System;
using System.Windows.Input;

namespace RobotNES;

public class Command(Action execute) : ICommand
{
    public bool CanExecute(object? parameter)
    {
        return true;
    }

    public void Execute(object? parameter)
    {
        execute();
    }

    public event EventHandler? CanExecuteChanged;
}