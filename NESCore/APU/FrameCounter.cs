namespace NESCore.APU;

public class FrameCounter
{
    private uint _cycles;
    private int _resetDelay = -1;
    private bool _isFourStepMode = true;
    private bool _irqInhibit;

    private bool _pendingIrqClear; // Waiting for a PUT -> GET transition

    public bool IsPutCycle { get; private set; }
    public bool IrqFlag { get; private set; }
    public bool IrqLine { get; private set; }

    public void RequestIrqClear()
    {
        _pendingIrqClear = true;
    }

    public void WriteControlRegister(byte data)
    {
        // MI-- ----
        // M: 0 = freerun 1 = external
        // I: IRQ inhibit

        // 60/120/240 Hz 
        //frame counter register

        // NESDEV:
        // Writing to this register resets the counter to 0.
        // If the write occurs during an APU cycle, the effects occur 3 CPU cycles after the write cycle,
        // and if the write occurs between APU cycles, the effects occurs 4 CPU cycles after the write cycle.

        _isFourStepMode = (data & 0x80) == 0;
        _irqInhibit = (data & 0x40) != 0;
        if (_irqInhibit)
        {
            IrqFlag = false;
            IrqLine = false;
            _pendingIrqClear = false;
        }

        _resetDelay = IsPutCycle ? 3 : 4;
    }

    public void Tick(Action clockQuarterFrame, Action clockHalfFrame)
    {
        if (IsPutCycle && _pendingIrqClear)
        {
            _pendingIrqClear = false;
            IrqFlag = false;
            IrqLine = false;
        }
        
        IsPutCycle = !IsPutCycle;

        AdvanceCounter(clockQuarterFrame, clockHalfFrame);

        if (_isFourStepMode)
        {
            StepFourStepMode(clockQuarterFrame, clockHalfFrame);
        }
        else
        {
            StepFiveStepMode(clockQuarterFrame, clockHalfFrame);
        }
    }

    private void AdvanceCounter(Action clockQuarterFrame, Action clockHalfFrame)
    {
        if (_resetDelay > 0)
        {
            _resetDelay--;
            if (_resetDelay == 0)
            {
                _cycles = 0;
                _resetDelay = -1;
                if (!_isFourStepMode)
                {
                    clockHalfFrame();
                    clockQuarterFrame();
                }
                return;
            }
        }
        _cycles++;
    }

    private void StepFourStepMode(Action clockQuarterFrame, Action clockHalfFrame)
    {
        switch (_cycles)
        {
            case 7457:
            case 22371:
                clockQuarterFrame();
                break;
            case 14913:
                clockQuarterFrame();
                clockHalfFrame();
                break;
            case 29828:
                IrqFlag = true;
                break;
            case 29829:
                clockQuarterFrame();
                clockHalfFrame();
                IrqFlag = true;
                if (!_irqInhibit) IrqLine = true;
                break;
            
            case 29830:
                IrqFlag = !_irqInhibit;
                if (!_irqInhibit) IrqLine = true;
                _cycles = 0;
                break;
        }
    }

    private void StepFiveStepMode(Action clockQuarterFrame, Action clockHalfFrame)
    {
        switch (_cycles)
        {
            case 7457:
            case 22371:
                clockQuarterFrame();
                break;
            case 14913:
            case 37281:
                clockQuarterFrame();
                clockHalfFrame();
                break;
            case >= 37282:
                _cycles = 0;
                break;
        }
    }

    public void SaveState(SaveState.StateWriter w)
    {
        w.Write(IsPutCycle);
        w.WriteUInt(_cycles);
        w.Write(_resetDelay);
        w.Write(_pendingIrqClear);
        w.Write(_isFourStepMode);
        w.Write(_irqInhibit);
        w.Write(IrqFlag);
        w.Write(IrqLine);
    }

    public void LoadState(SaveState.StateReader r)
    {
        IsPutCycle = r.ReadBool();
        _cycles = r.ReadUInt();
        _resetDelay = r.ReadInt();
        _pendingIrqClear = r.ReadBool();
        _isFourStepMode = r.ReadBool();
        _irqInhibit = r.ReadBool();
        IrqFlag = r.ReadBool();
        IrqLine = r.ReadBool();
    }
}