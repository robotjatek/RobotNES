using Serilog;

namespace NESCore.APU
{
    public class Apu : IApu
    {
        private readonly ILogger _logger;
        private readonly FrameCounter _frameCounter = new();
        
        /// <summary>
        /// F (frame counter IRQ) bit
        /// </summary>
        public const byte STATUS_FRAME_COUNTER_FLAG = 0x40;

        private byte _status;
        
        // Save state: _sampleTimer (double) is written directly; _prevInput/_prevOutput are
        // declared later in this class but are still serialized here.
        private const double CpuCyclesPerSample = 1.789773 * 1000 * 1000 / 44100.0; // NTSC cpu clock
        private double _sampleTimer;
        private readonly float[] _sampleBuffer = new float[735]; // 44 100 Hz / 60 FPS = 735
        private int _sampleIndex;
        private float _phase;
        private float _prevInput;
        private float _prevOutput;
        public event IApu.SamplesReadyHandler? SamplesReady;
        
        private readonly PulseChannel _pulseChannel1 = new(true);
        private readonly PulseChannel _pulseChannel2 = new(false);
        private readonly TriangleChannel _triangleChannel = new();
        private readonly NoiseChannel _noiseChannel = new();
        
        public Func<ushort, byte>? MemoryRead { get; set; }
        public Action<int>? StallCpu { get; set; }
        private readonly DmcChannel _dmcChannel;

        public Apu(ILogger logger)
        {
            _logger = logger;
            _dmcChannel = new DmcChannel(address => MemoryRead?.Invoke(address) ?? 0, cycles => StallCpu?.Invoke(cycles));
        }
        
        public bool IrqFlag => _frameCounter.IrqLine || _dmcChannel.IrqFlag;

        public void Tick()
        {
            _frameCounter.Tick(ClockQuarterFrame, ClockHalfFrame);
            _triangleChannel.Tick();
            _noiseChannel.Tick();
            _dmcChannel.Tick();
            
            if (!_frameCounter.IsPutCycle)
            {
                _pulseChannel1.Tick();
                _pulseChannel2.Tick();
            }
            
            MixSamples();
        }

        public byte Read(ushort address)
        {
            if (address == 0x4015)
            {
                byte result = 0;
                if (_pulseChannel1.LengthCounter > 0) result |= 0x01;
                if (_pulseChannel2.LengthCounter > 0) result |= 0x02;
                if (_triangleChannel.LenghtCounter > 0) result |= 0x04;
                if (_noiseChannel.LengthCounter > 0) result |= 0x08;
                if (_dmcChannel.BytesRemaining > 0) result |= 0x10;
                if (_frameCounter.IrqFlag) result |= 0x40;
                if (_dmcChannel.IrqFlag) result |= 0x80;

                _frameCounter.RequestIrqClear();
                return result;
            }
            
            _logger.Debug("Read from APU address 0x{Address:X4} is ignored", address);
            return 0;
        }

        public void Write(ushort address, byte data)
        {
            switch (address)
            {
                case >= 0x4000 and <= 0x4003:
                    _pulseChannel1.Write((ushort)(address - 0x4000), data);
                    return;
                case >= 0x4004 and <= 0x4007:
                    _pulseChannel2.Write((ushort)(address - 0x4004), data);
                    return;
                case >= 0x4008 and <= 0x400B:
                    _triangleChannel.Write((ushort)(address - 0x4008), data);
                    return;
                case >= 0x400C and <= 0x400F:
                    _noiseChannel.Write((ushort)(address - 0x400C), data);
                    return;
                case >= 0x4010 and <= 0x4013:
                    _dmcChannel.Write((ushort)(address - 0x4010), data);
                    return;
                case 0x4015:
                    // ---D NT21
                    _pulseChannel1.Enabled = (data & 0b1) > 0;
                    _pulseChannel2.Enabled = (data & 0b10) > 0;
                    _triangleChannel.Enabled = (data & 0b100) > 0;
                    _noiseChannel.Enabled = (data & 0b1000) > 0;
                    _dmcChannel.Enabled =  (data & 0b10000) > 0;
                    return;
                case 0x4017:
                    _frameCounter.WriteControlRegister(data);
                    return;
                default:
                    _logger.Debug("Write to APU address 0x{Address:X4} is ignored. Value: 0x{Data:X2}", address, data);
                    break;
            }
        }

        private void ClockHalfFrame()
        {
            _pulseChannel1.TickLenghtCounter();
            _pulseChannel1.TickSweep();
            _pulseChannel2.TickLenghtCounter();
            _pulseChannel2.TickSweep();
            _triangleChannel.TickLengthCounter();
            _noiseChannel.TickLengthCounter();
        }
        
        private void ClockQuarterFrame()
        {
            _pulseChannel1.TickEnvelope();
            _pulseChannel2.TickEnvelope();
            _triangleChannel.TickLinearCounter();
            _noiseChannel.TickEnvelope();
        }
        
        private void MixSamples()
        {
            _sampleTimer += 1.0;
            if (_sampleTimer >= CpuCyclesPerSample)
            {
                _sampleTimer -= CpuCyclesPerSample;
                var triangle = _triangleChannel.GetOutput();
                var noise = _noiseChannel.GetOutput();
                var pulseSum = _pulseChannel1.GetOutput() + _pulseChannel2.GetOutput();
                var dmc = _dmcChannel.GetOutput();
                var tndDenominator = (triangle / 8227.0f) + (noise / 12241.0f) + (dmc / 22638.0f);
                var tOut = tndDenominator == 0f ? 0f : 159.79f / ((1.0f / tndDenominator) + 100.0f);
                var pulseOut = pulseSum == 0 ? 0f : 95.88f / ((8128.0f / pulseSum) + 100.0f); // https://www.nesdev.org/wiki/APU_Mixer
                var sample = (pulseOut + tOut) * 1.5f;
                var filtered = sample - _prevInput + 0.9985f * _prevOutput;
                _prevInput = sample;
                _prevOutput = filtered;
                _sampleBuffer[_sampleIndex++] = Math.Clamp(filtered, -1f, 1f);

                if (_sampleIndex >= _sampleBuffer.Length)
                {
                    SamplesReady?.Invoke(_sampleBuffer, _sampleIndex);
                    _sampleIndex = 0;
                }
            }
        }
        
        internal void SaveState(SaveState.StateWriter w)
        {
            _frameCounter.SaveState(w);
            w.WriteDouble(_sampleTimer);
            w.WriteUInt((uint)_sampleIndex);
            w.WriteFloat(_prevInput);
            w.WriteFloat(_prevOutput);
            _pulseChannel1.SaveState(w);
            _pulseChannel2.SaveState(w);
            _triangleChannel.SaveState(w);
            _noiseChannel.SaveState(w);
            _dmcChannel.SaveState(w);
        }

        internal void LoadState(SaveState.StateReader r)
        {
            _frameCounter.LoadState(r);
            _sampleTimer = r.ReadDouble();
            _sampleIndex = (int)r.ReadUInt();
            _prevInput = r.ReadFloat();
            _prevOutput = r.ReadFloat();
            _pulseChannel1.LoadState(r);
            _pulseChannel2.LoadState(r);
            _triangleChannel.LoadState(r);
            _noiseChannel.LoadState(r);
            _dmcChannel.LoadState(r);
        }
    }
}
