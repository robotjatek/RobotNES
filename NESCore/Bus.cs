using NESCore.APU;
using NESCore.Cartridge;
using NESCore.PPU;
using NESCore.SaveState;

using Serilog;

namespace NESCore
{
    public class Bus : IBUS
    {
        public event OamDmaEventHandler? OamDmaEvent;
        public uint Cycles { get; private set; }
        public bool Irq => _apu.IrqFlag ||  _cartridge.Mapper.IrqPending;

        private readonly ICartridge _cartridge;
        private readonly IMemory _memory;
        private readonly IPPU _ppu;
        private readonly IController _controller1;
        private readonly IController _controller2;
        private readonly IApu _apu;
        private readonly ILogger _logger;
        
        private bool _lastNmiLine;
        public bool NmiLatched { get; private set; }
        public bool NmiReadyForCpu { get; private set; }
        
        private readonly BusData _busData = new();
        
        private class BusData
        {
            public byte Value { get; private set; }

            public byte Drive(byte value)
            {
                Value = value;
                return value;
            }

            public void Load(byte value) => Value = value;
        }

        internal void SaveState(StateWriter w)
        {
            w.Write(Cycles);
            w.Write(_lastNmiLine);
            w.Write(NmiLatched);
            w.Write(NmiReadyForCpu);
            w.Write(_busData.Value);
        }

        internal void LoadState(StateReader r)
        {
            Cycles = r.ReadUInt();
            _lastNmiLine = r.ReadBool();
            NmiLatched = r.ReadBool();
            NmiReadyForCpu = r.ReadBool();
            _busData.Load(r.ReadByte());
        }

        public Bus(ICartridge cartridge, IMemory memory, IPPU ppu, IController controller1, IController controller2, IApu apu, ILogger logger)
        {
            _logger = logger;
            _cartridge = cartridge;
            _memory = memory;
            _ppu = ppu;
            _controller1 = controller1;
            _controller2 = controller2;
            _apu = apu;
            _apu.MemoryRead = ReadMemoryOnly;
            _apu.StallCpu = StallCpu;
        }

        private byte ReadMemoryOnly(ushort address)
        {
            byte data;
            if (IsInInternalMemory(address))
            {
                data = InternalMemoryRead(address);
            }
            else if (IsInCartridgeArea(address))
            {
                data = _busData.Drive(_cartridge.TryRead(address, out var value) ? value : _busData.Value);
            }
            else if (IsInPpuArea(address))
            {
                data = PpuRead(address);
            }
            else if (address == 0x4016)
            {
                data = ReadController(_controller1.ReadNextButton());
            }
            else if (address == 0x4017)
            {
                data = ReadController(_controller2.ReadNextButton());
            }
            else if (address == 0x4015)
            {
                // 0x4015 does not drive the bus!
                var apuStatus = _apu.Read(address);
                data = (byte)((apuStatus & 0b1101_1111) | (_busData.Value & 0b0010_0000));
            }
            else if (IsInApuArea(address))
            {
                _apu.Read(address); // ignore apu reads
                data = _busData.Value; // return openbus
            }
            else
            {
                _logger.Warning("Unsupported read from 0x{Address:X4}", address);
                data = _busData.Value;
            }

            return data;
        }

        public byte Read(ushort address)
        {
            BeginCpuCycle();
            
            // PPU $2002 suppression depends on the dot when the read begins, not when the byte is latched.
            if (IsInPpuArea(address) && (address & 0x0007) == 0x0002)
            {
                _ppu.BeginStatusRead();
            }
            
            _ppu.Run(2);
            _apu.Tick();
            var data = ReadMemoryOnly(address);
            _ppu.Run(1);
            EndCpuCycle();
            return data;
        }

        private byte ReadController(byte buttons)
        {
            // The shift register only drives bits 4-0. Bits 7-5 are left floating and repeat
            // whatever was on them before, which is why an idle port usually reads $40 and a
            // pressed one $41.
            return _busData.Drive((byte)((_busData.Value & 0xF8) | (buttons & 0x07)));
        }

        public void Write(ushort address, byte data)
        {
            BeginCpuCycle();
            _busData.Drive(data);
            _ppu.Run(3);
            _apu.Tick();
            
            if (IsInInternalMemory(address))
            {
                InternalMemoryWrite(address, data);
            }
            else if (IsInCartridgeArea(address))
            {
                _cartridge.Write(address, data);
            }
            else if (IsInPpuArea(address))
            {
                PpuWrite(address, data);
            }
            else if (address == 0x4014)
            {
                OamDmaEvent?.Invoke(data);
            }
            else if (address == 0x4016)
            {
                _controller1.StrobeWrite(data);
                _controller2.StrobeWrite(data);
            }
            else if (address == 0x4017)
            {
                // APU frame counter register
                _apu.Write(address, data);
            }
            else if (IsInApuArea(address))
            {
                _apu.Write(address, data);
            }
            else
            {
                _logger.Warning("Unsupported write to 0x{Address:X4}", address);
                throw new NotImplementedException();
            }
            EndCpuCycle();
        }
        
        public void PpuOamDma(byte value)
        {
            BeginCpuCycle();
            _busData.Drive(value);
            _ppu.Run(3);
            _ppu.OamDMAWrite(value);
            _apu.Tick();
            EndCpuCycle();
        }

        public void StallCpu(int cycles)
        {
            for (var i = 0; i < cycles; i++)
            {
                BeginCpuCycle();
                _ppu.Run(3);
                _apu.Tick();
                EndCpuCycle();
            }
        }

        private static bool IsInInternalMemory(ushort address)
        {
            return address <= 0x1fff;
        }

        private static bool IsInCartridgeArea(ushort address)
        {
            return address >= 0x4020;
        }

        private static bool IsInPpuArea(ushort address)
        {
            return address is >= 0x2000 and <= 0x3FFF;
        }

        private static bool IsInApuArea(ushort address)
        {
            return address is >= 0x4000 and <= 0x4013 or 0x4015;
        }

        private byte InternalMemoryRead(ushort address)
        {
            var mirroredAddress = (ushort)(address & 0x7ff);
            if (address != mirroredAddress)
            {
                _logger.Debug("Mirrored internal memory address accessed: {Address} => {MirroredAddress}", address, mirroredAddress);
            }

            return _busData.Drive(_memory.Read(mirroredAddress));
        }

        private void InternalMemoryWrite(UInt16 address, byte data)
        {
            var mirroredAddress = (ushort)(address & 0x7ff);
            if (address != mirroredAddress)
            {
                _logger.Debug("Mirrored internal memory address accessed: {Address} => {MirroredAddress}", address, mirroredAddress);
            }
            _memory.Write(mirroredAddress, data);
        }

        private byte PpuRead(ushort address)
        {
            var mirroredAddress = (ushort)(0x2000 + (address & 0x0007));
            if (address != mirroredAddress)
            {
                _logger.Warning("Mirrored ppu address accessed: {Address} => {MirroredAddress}", address, mirroredAddress);
            }
            return _busData.Drive(_ppu.Read(mirroredAddress)); // TODO: tryread for ppu
        }

        private void PpuWrite(ushort address, byte data)
        {
            var mirroredAddress = (ushort)(0x2000 + (address & 0x0007));
            if (address != mirroredAddress)
            {
                _logger.Warning("Mirrored ppu address accessed: {Address} => {MirroredAddress}", address, mirroredAddress);
            }
            _ppu.Write(mirroredAddress, data);
        }
        
        public void AcknowledgeNmi()
        {
            NmiLatched = false;
            NmiReadyForCpu = false;
        }

        private void BeginCpuCycle()
        {
            NmiReadyForCpu = NmiLatched;
            Cycles++;
        }

        private void EndCpuCycle()
        {
            var currentNmiLine = _ppu.NmiOutput;
            if (!_lastNmiLine && currentNmiLine)
            {
                NmiLatched = true;
            }
            _lastNmiLine = currentNmiLine;
        }
    }
}