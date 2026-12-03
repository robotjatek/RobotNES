using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NESCore;
using NESCore.Cartridge;
using RobotNES.Settings;
using Serilog;

namespace RobotNES
{
    public class NesFile(string path, string name, string mapper, bool supported)
    {
        public string Path => path;

        public string Name => name;

        public string Mapper => mapper;
        
        public bool Supported => supported;
    }

    public sealed class MainWindowViewModel : INotifyPropertyChanged
    {
        public ObservableCollection<NesFile> NesFiles { get; private set; } = [];

        private readonly ILogger _logger;
        private NesSystem? _nesSystem;
        private readonly AudioPlayer _audioPlayer = new();
        
        public WriteableBitmap FrameBuffer { get; } = new(256, 240, 96.0, 96.0, PixelFormats.Bgr24, null);

        private readonly Int32Rect _bitmapRect = new(0, 0, 256, 240);
        private readonly Stopwatch _stopwatch = new();
        private readonly double[] _frameTimes = new double[60];
        private int _frameIndex;

        /// <summary>True while a ROM is running: hides the ROM list, shows the frame buffer.</summary>
        public bool IsEmulating
        {
            get;
            private set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsNotEmulating));
            }
        }

        public bool IsNotEmulating => !IsEmulating;

        public string Title
        {
            get;
            private set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
            }
        } = "RobotNES";

        private readonly Dictionary<int, string> _mappers = new()
        {
            { 0, "NROM" },
            { 1, "MMC1" },
            { 2, "UNROM" },
            { 3, "CNROM" },
            { 4, "MMC3" },
            { 7, "AOROM" },
            { 87, "J87" },
        };

        public MainWindowViewModel()
        {
            _logger = CreateLogger();
            var romsPath = Path.Combine(Environment.CurrentDirectory, "ROMs");
            if (!Directory.Exists(romsPath)) return;
            
            var directory = new DirectoryInfo(romsPath);
            var nesFiles = directory.GetFiles("*.nes", SearchOption.TopDirectoryOnly);
            foreach (var nesFile in nesFiles)
            {
                var rawBytes = File.ReadAllBytes(nesFile.FullName);
                var header = new CartridgeHeader(rawBytes.AsSpan()[..16]);
                if (!header.IsValid) continue;
                
                var mapper = _mappers.GetValueOrDefault(header.MapperID) ?? "Unknown";
                NesFiles.Add(new NesFile(nesFile.FullName, nesFile.Name, $"{mapper} ({header.MapperID})", _mappers.ContainsKey(header.MapperID)));
            }
        }

        public int SelectedSaveSlot { get; set; }

        // The ListView selection, surfaced so the double-click command can take it as its
        // parameter without any code-behind (see EventCommand).
        public NesFile? SelectedItem
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                OnPropertyChanged();
            }
        }

        public ICommand SelectSaveSlot => new RelayCommand<string>(selected =>
        {
            SelectedSaveSlot = int.Parse(selected ?? "0");
            OnPropertyChanged(nameof(SelectedSaveSlot));
        });

        public ICommand NextSaveSlot => new Command(() =>
        {
            var next = (SelectedSaveSlot + 1) % 5;
            SelectedSaveSlot = next;
            OnPropertyChanged(nameof(SelectedSaveSlot));
        });

        public ICommand SaveToCurrentSlot => new Command(() =>
        {
            if (_nesSystem is null) return;
            // Handshake pause: ensures the CPU thread is parked at an instruction boundary before
            // Serialize reads shared state, so the snapshot is never torn.
            _nesSystem.PauseAndAwaitQuiesce();
            try
            {
                _nesSystem.State.Serialize(SaveStatePath());
                _logger.Information("Saved to slot {Slot}", SelectedSaveSlot);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Save failed for slot {Slot}", SelectedSaveSlot);
            }
            Resume();
        });

        public ICommand LoadFromCurrentSlot => new Command(() =>
        {
            if (_nesSystem is null) return;
            var path = SaveStatePath();
            if (!File.Exists(path))
            {
                _logger.Information("No save in slot {Slot}", SelectedSaveSlot);
                return;
            }
            // Handshake pause: ensures the CPU thread is parked at an instruction boundary before
            // Deserialize overwrites shared state, so the restore is never torn (SMB freeze race).
            _nesSystem.PauseAndAwaitQuiesce();
            try
            {
                _nesSystem.State.Deserialize(path);
                _logger.Information("Loaded slot {Slot}", SelectedSaveSlot);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Load failed for slot {Slot}", SelectedSaveSlot);
                MessageBox.Show(ex.Message, "Load failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            Resume();
        });

        private const string SavesDirectory = "saves";

        // A save state is bound to one ROM (enforced by the header fingerprint), so the file
        // name is derived from the loaded ROM plus the selected slot.
        private string SaveStatePath()
        {
            if (!Directory.Exists(SavesDirectory))
                Directory.CreateDirectory(SavesDirectory);
            var rom = string.IsNullOrEmpty(SelectedItem?.Name) ? "rom" : SelectedItem!.Name;
            var safe = string.Join("_", rom.Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(SavesDirectory, $"{safe}_{SelectedSaveSlot}.rns");
        }

        public ICommand OpenSettingsWindow => new Command(() =>
        {
            var settings = new SettingsWindow();
            settings.ShowDialog();
        });
        
        public ICommand OpenFileCommand => new RelayCommand<NesFile>(async void (file) =>
        {
            try
            {
                if (file is null || _nesSystem != null)
                    return;
                
                _logger.Information("Loading ROM: {Path}", file.Path);

                var system = new NesSystem(file.Path, _logger);
                system.FrameBufferReady += RenderFrame;
                system.Apu.SamplesReady += _audioPlayer.AddSamples;
                _nesSystem = system;

                _stopwatch.Restart();
                IsEmulating = true;
                
                await Task.Run(system.Run);
                await Stop();
            }
            catch (Exception ex)
            {
                _logger.Fatal(ex, "Unhandled error");
                MessageBox.Show($"Unhandled error: {ex.Message}.\n{ex.StackTrace}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                await Stop();
            }
        });

        public ICommand StopCommand => new Command(() =>
        {
            _ = Stop();
        });

        private const string ScreenshotsDirectory = "screenshots"; 
        public ICommand ScreenShotCommand => new Command(() =>
        {
            if (_nesSystem?.Running != true) return;

            if (!Directory.Exists(ScreenshotsDirectory))
            {
                Directory.CreateDirectory(ScreenshotsDirectory);
            }

            const int scale = 5;
            var width = FrameBuffer.PixelWidth * scale;
            var height = FrameBuffer.PixelHeight * scale;

            var image = new System.Windows.Controls.Image { Source = FrameBuffer, Width = width, Height = height };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            image.Measure(new Size(width, height));
            image.Arrange(new Rect(0, 0, width, height));

            var renderTarget = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            renderTarget.Render(image);

            var filePath = Path.Combine(ScreenshotsDirectory, $"screenshot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
            using var stream = new FileStream(filePath, FileMode.Create);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(renderTarget));
            encoder.Save(stream);
        });


        /// <summary>
        /// Forwards a controller button from the view (keyboard/gamepad) to the running system.
        /// The view must not reach into NesSystem, so input is routed through the ViewModel.
        /// </summary>
        public void PressButton(IController.Keys key)
        {
            _nesSystem?.PressControllerButton(key);
        }

        /// <summary>
        /// Pauses emulation on the running system (keeps state + the on-screen frame alive).
        /// Used when the window loses focus so the game is not destroyed, just halted.
        /// </summary>
        public void Pause() => _nesSystem?.Pause();

        public void Resume() => _nesSystem?.Resume();

        public bool IsPaused => _nesSystem?.IsPaused == true;

        public void ReleaseButton(IController.Keys key)
        {
            _nesSystem?.ReleaseControllerButton(key);
        }

        public bool IsRunning => _nesSystem?.Running == true;

        public async Task Stop()
        {
            var system = _nesSystem;
            if (system is null)
                return;

            _nesSystem = null;
            await Task.Run(system.Stop);
            system.FrameBufferReady -= RenderFrame;
            system.Apu.SamplesReady -= _audioPlayer.AddSamples;
            _audioPlayer.Clear();
            // The emulation thread has exited, so this thread has sole ownership of PRG-RAM:
            // flush any battery SRAM the ~1 Hz VBlank flush hasn't written yet.
            system.FlushSramOnClose();
            IsEmulating = false;
            _logger.Information("Stopped");
        }

        // Fires on the emulation thread: PPU -> VBlank -> this handler. The WriteableBitmap
        // has UI-thread affinity, so the copy is marshaled to the dispatcher.
        private void RenderFrame(byte[] frameBuffer)
        {
            var dispatcher = Application.Current?.Dispatcher;

            dispatcher?.BeginInvoke(() =>
            {
                FrameBuffer.Lock();
                var pixels = FrameBuffer.BackBuffer;
                var length = Math.Min(frameBuffer.Length, FrameBuffer.BackBufferStride * FrameBuffer.PixelHeight);
                Marshal.Copy(frameBuffer, 0, pixels, length);
                FrameBuffer.AddDirtyRect(_bitmapRect);
                FrameBuffer.Unlock();

                CountFps();
            });
        }

        private void CountFps()
        {
            _stopwatch.Stop();
            _frameTimes[_frameIndex] = _stopwatch.Elapsed.TotalMilliseconds;
            _frameIndex = (_frameIndex + 1) % _frameTimes.Length;

            var fps = 1000 / _frameTimes.Average();
            Title = $"RobotNES | {fps:F0} FPS";
            _stopwatch.Restart();
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private static ILogger CreateLogger()
        {
            try
            {
                if (File.Exists("RobotNES.log"))
                    File.Delete("RobotNES.log");
            }
            catch (IOException)
            {
                // Another instance owns the log; keep it and append via the shared lock below.
            }

            var config = new LoggerConfiguration().MinimumLevel.Information().WriteTo.Console();
            try
            {
                config = config.WriteTo.File("RobotNES.log", shared: true);
            }
            catch (Exception ex)
            {
                Console.WriteLine("File logging disabled: " + ex.Message);
            }

            return config.CreateLogger();
        }
    }
}
