using NESCore;
using System;
using System.Collections.Generic;
using System.Windows.Input;
using RobotNES.Settings;

namespace RobotNES
{
    public partial class MainWindow
    {
        private readonly GamepadListener _gamepadListener = new();

        private MainWindowViewModel Vm => (MainWindowViewModel)DataContext;

        public MainWindow()
        {
            InitializeComponent();
            // Gamepad button events route through the ViewModel to the running system.
            _gamepadListener.ButtonDown += ButtonDown;
            _gamepadListener.ButtonUp += ButtonUp;

            _gamepadListener.Start();
        }


        private void ButtonDown(GamepadListener.GamepadButtons button)
        {
            if (ControllerMappings.Instance.ControllerMap.TryGetValue(button, out var value))
                Vm.PressButton(value);
        }

        private void ButtonUp(GamepadListener.GamepadButtons button)
        {
            if (ControllerMappings.Instance.ControllerMap.TryGetValue(button, out var value))
                Vm.ReleaseButton(value);
        }

        private readonly Dictionary<Key, IController.Keys> _keyMap = new()
        {
            {Key.A, IController.Keys.A},
            {Key.S, IController.Keys.B},
            {Key.Left, IController.Keys.LEFT},
            {Key.Right, IController.Keys.RIGHT},
            {Key.Up, IController.Keys.UP},
            {Key.Down, IController.Keys.DOWN},
            {Key.Enter, IController.Keys.START},
            {Key.Space, IController.Keys.SELECT}
        };
        
        protected override async void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            switch (e.Key)
            {
                case Key.F2:
                    Vm.NextSaveSlot.Execute(null);
                    return;
                case Key.Enter:
                {
                    if (Vm.IsNotEmulating)
                    {
                        Vm.OpenFileCommand.Execute(Vm.SelectedItem);
                    }
                    break;
                }
            }

            if (!Vm.IsRunning) return;

            switch (e.Key)
            {
                case Key.Escape:
                    await Vm.Stop();
                    e.Handled = true;
                    return;
                case Key.F12:
                    Vm.ScreenShotCommand.Execute(null);
                    return;
                case Key.F1:
                    Vm.SaveToCurrentSlot.Execute(null);
                    return;
                case Key.F3:
                    Vm.LoadFromCurrentSlot.Execute(null);
                    return;
            }

            if (_keyMap.TryGetValue(e.Key, out var value))
            {
                Vm.PressButton(value);
                e.Handled = true;
            }
        }

        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            base.OnPreviewKeyUp(e);
            if (!Vm.IsRunning) return;
            if (!_keyMap.TryGetValue(e.Key, out var value)) return;

            Vm.ReleaseButton(value);
            e.Handled = true;
        }
        
        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            _gamepadListener.Stop();
            if (Vm.IsRunning)
                Vm.Pause();
        }
        
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            _gamepadListener.Start();
            if (Vm.IsPaused)
                Vm.Resume();
        }
    }
}
