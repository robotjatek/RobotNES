using System.Diagnostics;
using NESCore.APU;
using NESCore.Cartridge;
using NESCore.CPU;
using NESCore.CPU.Instructions;
using NESCore.Mappers;
using NESCore.PPU;
using NESCore.SaveState;
using Serilog;

namespace NESCore
{
    public class SystemState(SaveStateContext context)
    {
        public void Serialize(string name)
        {
            SaveStateManager.Save(name, context);
        }

        public void Deserialize(string name)
        {
            SaveStateManager.Load(name, context);
        }

        /// <summary>
        /// Flush battery SRAM to its sidecar if it changed since the last flush. Called from the
        /// emulation thread at VBlank and from the UI thread at close/switch (after the
        /// emu thread has stopped). Both run when the emulation thread owns PRG-RAM, so no lock.
        /// </summary>
        public void FlushSram() => _lastFlushedSram = SramStore.FlushIfChanged(context, _lastFlushedSram);

        // Snapshot of SRAM as of the last flush, used to skip redundant disk writes.
        private byte[]? _lastFlushedSram;
    }
    
    public delegate void FrameBufferReadyEvent(byte[] frameBuffer);

    public class NesSystem
    {
        public SystemState State { get; }
        
        public event FrameBufferReadyEvent? FrameBufferReady;
        public bool Running => _running;

        private volatile bool _running;
        private volatile bool _paused;
        // Set by the emulation thread when it is parked at an instruction boundary (i.e. between
        // RunInstruction calls) due to _paused. Read by PauseAndAwaitQuiesce() to guarantee the CPU
        // is idle before a save/load mutates shared state.
        private volatile bool _parked;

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
        // Counts VBlanks so the battery-SRAM flush fires ~1 Hz on the emulation thread.
        private int _sramVblankTick;

        public NesSystem(string cartridgePath, ILogger logger)
        {
            _logger = logger;
            var cartridge = LoadCartridge(cartridgePath, () => _bus!); //TODO: move cartridge load out of this class

            var controller1 = new Controller(_logger);
            _controller1 = controller1;
            var controller2 = new Controller(_logger);
            var apu = new Apu(_logger);
            Apu = apu;

            var memory = new Memory();
            var ppuRegisters = new PPURegisters();
            var ppuMemory = new PpuMemory(cartridge, ppuRegisters, _logger);
            var ppu = new Ppu(ppuRegisters, ppuMemory, cartridge, _logger);
            _ppu = ppu;
            var bus = new Bus(cartridge, memory, ppu, controller1, controller2, apu, _logger);
            _bus = bus;

            //TODO: Move this CPU creation block to a factory
            var instructions = new CpuInstructions().InstructionSet;
            var registers = new Registers();
            var cpu = new Cpu(bus, registers, instructions, _logger);
            _cpu = cpu;
            _bus.OamDmaEvent += _cpu.HandleDma;
            // Frame delivery and CPU interruption are separate: VBlank fires every frame,
            // NMIEvent only when the ROM has enabled NMI in PPU control.
            _ppu.VBlank += OnVBlank;

            var context = new SaveStateContext(
                cartridgePath, cartridge, cartridge.Header, registers, cpu, bus, memory, ppu, ppuMemory, apu,
                controller1, controller2, cartridge.Mapper);
            State = new SystemState(context);

            // Battery-backed SRAM restore: must run before Run() so the game sees its saved
            // save-game data on the very first frame. Missing file => silent no-op (zeroed RAM).
            SramStore.LoadInto(context);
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
                    // Publish that we are parked at an instruction boundary BEFORE yielding, so a
                    // concurrent PauseAndAwaitQuiesce() only proceeds once the CPU cannot be in the
                    // middle of RunInstruction() mutating the objects a save/load is reading/writing.
                    _parked = true;
                    // Sleep (not SpinWait) so a paused game doesn't peg a core at 100%.
                    Thread.Sleep(1);
                    continue;
                }
                _parked = false;
                _cpu.RunInstruction();
            }
        }
        
        public void Stop()
        {
            _running = false;
            _logger.Information("Stopping emulation...");
        }

        public void Pause()
        {
            _paused = true;
        }

        /// <summary>
        /// Sets the pause flag and blocks until the emulation thread is provably parked at an
        /// instruction boundary. Call this before Serialize/Deserialize so the CPU thread cannot be
        /// mid-RunInstruction() mutating CPU/PPU/APU/Memory state while the UI thread reads or
        /// overwrites it (the SMB "freeze after load" race). Bounded: spins briefly then sleeps so
        /// it never hard-hangs the UI thread if the emu thread is wedged.
        /// </summary>
        public void PauseAndAwaitQuiesce()
        {
            _paused = true;
            // If the emulation loop isn't running, there is no thread mutating shared state, so the
            // CPU is trivially quiesced. (Also avoids spinning forever if Run() was never started and
            // _parked could never be published true.)
            if (!_running) return;
            // Bounded wait: the emu thread parks within one instruction (~microseconds).
            var spins = 0;
            while (!_parked)
            {
                if (spins++ < 1000)
                    Thread.SpinWait(20);
                else
                    Thread.Sleep(1);
            }
        }

        public void Resume()
        {
            _paused = false;
        }

        /// <summary>
        /// Final battery-SRAM flush at shutdown. The emulator thread must have already exited
        /// (call after <see cref="Stop"/>'s thread joined) so this thread has sole ownership of
        /// PRG-RAM. Compare-before-write means it writes only if the VBlank flushes missed a
        /// change in the final sub-second window.
        /// </summary>
        public void FlushSramOnClose() => State.FlushSram();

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
            // Battery SRAM: flush-once-per-second on the emulation thread. The emu thread owns
            // PrgRam at this point, so the flush needs no lock; compare-before-write keeps it a
            // no-op unless the game actually changed SRAM.
            if (++_sramVblankTick >= 60)
            {
                _sramVblankTick = 0;
                State.FlushSram();
            }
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