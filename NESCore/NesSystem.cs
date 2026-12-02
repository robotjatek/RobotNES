using System.Diagnostics;
using NESCore.APU;
using NESCore.Cartridge;
using NESCore.CPU;
using NESCore.CPU.Instructions;
using NESCore.Mappers;
using NESCore.PPU;
using Serilog;

namespace NESCore
{
    public delegate void FrameBufferReadyEvent(byte[] frameBuffer);

    public class NesSystem
    {
        public event FrameBufferReadyEvent? FrameBufferReady;
        public bool Running => _running;

        private volatile bool _running;
        private volatile bool _paused;

        /// <summary>
        /// Pause keeps the frame loop (and thus frame delivery / VBlank) alive so the last
        /// rendered frame stays on screen, but stops advancing the CPU. Unlike Stop() this does
        /// NOT tear down emulation, so all state (RAM/CPU/PPU) is preserved for resume.
        /// </summary>
        public bool IsPaused
        {
            get => _paused;
            set => _paused = value;
        }

        private readonly ILogger _logger;
        private readonly IBUS _bus;
        private readonly ICpu _cpu;
        private readonly IPPU _ppu;
        public IApu Apu { get; }
        private readonly IController _controller1;
        private long _nextFrameTimestamp;
        private static readonly long FrameIntervalTicks = Stopwatch.Frequency / 60;

        public NesSystem(string cartridgePath, ILogger logger)
        {
            _logger = logger;
            var cartridge = LoadCartridge(cartridgePath, () => _bus!); //TODO: move cartridge load out of this class

            _controller1 = new Controller(_logger);
            IController controller2 = new Controller(_logger);
            Apu = new Apu(_logger);

            IMemory memory = new Memory();
            var ppuRegisters = new PPURegisters();
            _ppu = new Ppu(ppuRegisters, new PpuMemory(cartridge, ppuRegisters, _logger), cartridge, _logger);
            _bus = new Bus(cartridge, memory, _ppu, _controller1, controller2, Apu, _logger);

            //TODO: Move this CPU creation block to a factory
            var instructions = new CpuInstructions().InstructionSet;
            var registers = new Registers();
            _cpu = new Cpu(_bus, registers, instructions, _logger);
            _bus.OamDmaEvent += _cpu.HandleDma;
            // Frame delivery and CPU interruption are separate: VBlank fires every frame,
            // NMIEvent only when the ROM has enabled NMI in PPU control.
            _ppu.VBlank += OnVBlank;
        }

        public void Run()
        {
            _nextFrameTimestamp = Stopwatch.GetTimestamp() + FrameIntervalTicks;
            _running = true;
            // Keep spinning while running so VBlank/frame delivery continues (the paused screen
            // stays visible). While paused we skip CPU work entirely - no emulation progress -
            // but yield the thread. Stop() sets _running=false and the loop exits cleanly.
            while (_running)
            {
                if (IsPaused)
                {
                    // Sleep (not SpinWait) so a paused game doesn't peg a core at 100%.
                    Thread.Sleep(1);
                    continue;
                }
                _cpu.RunInstruction();
            }
        }

        public void Stop()
        {
            _running = false;
            _logger.Information("Stopping emulation...");
        }

        public void Start()
        {
            _running = true;
        }

        public void Pause()
        {
            _paused = true;
        }

        public void Resume()
        {
            _paused = false;
        }

        public void PressControllerButton(IController.Keys key)
        {
            _controller1.PressKey(key);
        }

        public void ReleaseControllerButton(IController.Keys key)
        {
            _controller1.ReleaseKey(key);
        }

        private void OnVBlank(byte[] framebuffer)
        {
            FrameBufferReady?.Invoke(framebuffer);
            LimitFrameRate();
        }

        private ICartridge LoadCartridge(string path, Func<IBUS> getBus)
        {
            var parser = new CartridgeParser(new MapperFactory(_logger));
            return parser.LoadCartridge(path, getBus);
        }

        private void LimitFrameRate()
        {
            var now = Stopwatch.GetTimestamp();
            var remainingTicks = _nextFrameTimestamp - now;

            if (remainingTicks > 0)
            {
                var twoMsTicks = Stopwatch.Frequency / 500;
                while (_nextFrameTimestamp - Stopwatch.GetTimestamp() > twoMsTicks)
                {
                    Thread.Sleep(1);
                }

                while (Stopwatch.GetTimestamp() < _nextFrameTimestamp)
                {
                    Thread.SpinWait(10);
                }
            }

            _nextFrameTimestamp += FrameIntervalTicks;
            if (_nextFrameTimestamp < Stopwatch.GetTimestamp())
            {
                _nextFrameTimestamp = Stopwatch.GetTimestamp() + FrameIntervalTicks;
            }
        }
    }
}