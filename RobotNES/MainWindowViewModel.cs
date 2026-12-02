using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using RobotNES.Settings;

namespace RobotNES
{
    public class NesFile
    {
        public string Path { get; init; }

        public string Name { get; init; }

        public NesFile(string path, string name)
        {
            Path = path;
            Name = name;
        }
    }

    public class MainWindowViewModel : INotifyPropertyChanged
    {
        public ObservableCollection<NesFile> NesFiles { get; private set; } = new ObservableCollection<NesFile>();

        public MainWindowViewModel()
        {
            var romsPath = Path.Combine(Environment.CurrentDirectory, "ROMs");
            if (Directory.Exists(romsPath))
            {
                var directory = new DirectoryInfo(romsPath);
                var nesFiles = directory.GetFiles("*.nes", SearchOption.TopDirectoryOnly);
                foreach (var nesFile in nesFiles)
                {
                    NesFiles.Add(new NesFile(nesFile.FullName, nesFile.Name));
                }
            }
        }

        public int SelectedSaveSlot { get; set; } = 1;

        public ICommand SelectSaveSlot => new RelayCommand<string>((selected) =>
        {
            SelectedSaveSlot = int.Parse(selected ?? "0");
            OnPropertyChanged(nameof(SelectedSaveSlot));
        });

        public ICommand SaveToCurrentSlot => new Command(() =>
        {
            Console.WriteLine(SelectedSaveSlot);
        });

        public ICommand OpenSettingsWindow => new Command(() =>
        {
            var settings = new SettingsWindow();
            settings.ShowDialog();
        });

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
