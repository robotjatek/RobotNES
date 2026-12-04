using Serilog;
using Serilog.Events;

namespace NESCore.CPU
{
    public class Cpu : ICpu
    {
        private readonly IBUS _bus;
        private readonly IRegisters _registers;
        private readonly IReadOnlyList<Action<IBUS, IRegisters>> _instructions;
        private readonly ILogger _logger;
        private bool _irqPending;

        private bool _dma;
        private byte _dmaCpuPage;

        public Cpu(IBUS bus, IRegisters registers, IReadOnlyList<Action<IBUS, IRegisters>> instructions,
            ILogger logger)
        {
            _logger = logger;
            _bus = bus;
            _registers = registers;
            _instructions = instructions;
            _registers.PC = (ushort)(_bus.Read(0xfffd) << 8 | _bus.Read(0xfffc));
        }

        public void HandleDma(byte cpuPage)
        {
            _dma = true;
            _dmaCpuPage = cpuPage;
        }

        public void RunInstruction()
        {
            if (_bus.NmiReadyForCpu)
            {
                DoNmi();
                return;
            }

            if (_dma)
            {
                DoDma(_dmaCpuPage);
                return;
            }

            if (_irqPending)
            {
                _irqPending = false;
                DoIrq();
                return;
            }

            var instructionCode = Fetch();
            var irqEnabledBeforeInstruction = !_registers.GetInterruptDisableFlag();
            var instruction = _instructions[instructionCode];
            if (_logger.IsEnabled(LogEventLevel.Debug))
            {
                _logger.Debug("{RegistersPc:X4} {InstructionCode:X2}", _registers.PC - 1, instructionCode);
            }

            instruction(_bus, _registers);
            
            if (instructionCode is Opcodes.BRK or Opcodes.RTI)
            {
                irqEnabledBeforeInstruction = !_registers.GetInterruptDisableFlag();
            }
            
            _irqPending = _bus.Irq && irqEnabledBeforeInstruction;
        }

        private byte Fetch()
        {
            return _bus.Read(_registers.PC++);
        }

        private void Push16(ushort value)
        {
            var pcLow = (byte)(value & 0xff);
            var pcHigh = (byte)((value & 0xff00) >> 8);

            Push8(pcHigh);
            Push8(pcLow);
        }

        private void Push8(byte value)
        {
            _bus.Write((ushort)(0x100 | _registers.SP--), value);
        }

        private void DoNmi()
        {
            _bus.AcknowledgeNmi();
            _bus.Read(_registers.PC);
            _bus.Read(_registers.PC);
            
            Push16(_registers.PC);
            var statusToPush = (byte)((_registers.STATUS & ~FlagPositions.BREAK) | FlagPositions.UNUSED);
            Push8(statusToPush);
            _registers.SetInterruptDisableFlag(true);
            var addressLow = (ushort)_bus.Read(0xfffa);
            var addressHigh = (ushort)(_bus.Read(0xfffb) << 8);
            _registers.PC = (ushort)(addressHigh | addressLow);
        }

        private void DoIrq()
        {
            _bus.Read(_registers.PC);
            _bus.Read(_registers.PC);
            
            Push16(_registers.PC);
            // BREAK bit (bit 4) = 0, UNUSED bit (bit 5) = 1
            var statusToPush = (byte)((_registers.STATUS & ~FlagPositions.BREAK) | FlagPositions.UNUSED);
            Push8(statusToPush);
            _registers.SetInterruptDisableFlag(true);
            var addressLow = (ushort)_bus.Read(0xfffe);
            var addressHigh = (ushort)(_bus.Read(0xffff) << 8);
            _registers.PC = (ushort)(addressHigh | addressLow);
        }

        private void DoDma(byte cpuPage)
        {
            _dma = false;
            var startedOnOdd = _bus.Cycles % 2 == 1;
            _bus.Read(_registers.PC);
            if (startedOnOdd)
            {
                _bus.Read(_registers.PC);
            }
            
            var address = (ushort)(cpuPage << 8);
            for (var i = address; i < address + 0x100; i++)
            {
                _bus.PpuOamDma(_bus.Read(i));
            }
        }

        internal void SaveState(SaveState.StateWriter w)
        {
            w.Write(_dma);
            w.Write(_dmaCpuPage);
        }

        internal void LoadState(SaveState.StateReader r)
        {
            _dma = r.ReadBool();
            _dmaCpuPage = r.ReadByte();
        }
    }
}