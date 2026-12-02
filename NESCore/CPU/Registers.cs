namespace NESCore.CPU
{
    public class FlagPositions
    {
        public const byte CARRY =               0b0000_0001;
        public const byte ZERO =                0b0000_0010;
        public const byte INTERRUPT_DISABLE =   0b0000_0100;
        public const byte DECIMAL =             0b0000_1000;
        public const byte BREAK =               0b0001_0000;
        public const byte UNUSED =              0b0010_0000;
        public const byte OVERFLOW =            0b0100_0000;
        public const byte NEGATIVE =            0b1000_0000;
    }

    public class Registers : IRegisters
    {
        private byte _status = 0x24;  //Bit 5 is always set
        public ushort PC { get; set; } = 0;

        public byte A { get; set; } = 0;

        public byte X { get; set; } = 0;

        public byte Y { get; set; } = 0;

        public byte STATUS
        {
            get => (byte)(_status | 0x20);
            set => _status = value;
        }

        public byte SP { get; set; } = 0xFD;

        public void SetCarryFlag(bool flag)
        {
            if (flag)
            {
                EnableFlag(FlagPositions.CARRY);
            }
            else
            {
                DisableFlag(FlagPositions.CARRY);
            }
        }

        public void SetDecimalFlag(bool flag)
        {
            if (flag)
            {
                EnableFlag(FlagPositions.DECIMAL);
            }
            else
            {
                DisableFlag(FlagPositions.DECIMAL);
            }
        }

        public void SetInterruptDisableFlag(bool flag)
        {
            if (flag)
            {
                EnableFlag(FlagPositions.INTERRUPT_DISABLE);
            }
            else
            {
                DisableFlag(FlagPositions.INTERRUPT_DISABLE);
            }
        }

        public void SetNegativeFlag(bool flag)
        {
            if (flag)
            {
                EnableFlag(FlagPositions.NEGATIVE);
            }
            else
            {
                DisableFlag(FlagPositions.NEGATIVE);
            }
        }

        // Save state: _status is private (STATUS getter force-sets bit 5), so expose a
        // raw writer for restore that bypasses that mask.
        internal void SetRawStatus(byte value) => _status = value;

        internal void SaveState(SaveState.StateWriter w)
        {
            w.WriteUShort(PC);
            w.Write(A);
            w.Write(X);
            w.Write(Y);
            w.Write(_status);
            w.Write(SP);
        }

        internal void LoadState(SaveState.StateReader r)
        {
            PC = r.ReadUShort();
            A = r.ReadByte();
            X = r.ReadByte();
            Y = r.ReadByte();
            SetRawStatus(r.ReadByte());
            SP = r.ReadByte();
        }

        public void SetOverflowFlag(bool flag)
        {
            if (flag)
            {
                EnableFlag(FlagPositions.OVERFLOW);
            }
            else
            {
                DisableFlag(FlagPositions.OVERFLOW);
            }
        }

        public void SetZeroFlag(bool flag)
        {
            if (flag)
            {
                EnableFlag(FlagPositions.ZERO);
            }
            else
            {
                DisableFlag(FlagPositions.ZERO);
            }
        }

        private void EnableFlag(byte mask)
        {
            STATUS |= mask;
        }

        private void DisableFlag(byte mask)
        {
            STATUS &= (byte)~mask;
        }

        public bool GetCarryFlag()
        {
            return (STATUS & FlagPositions.CARRY) > 0;
        }

        public bool GetZeroFlag()
        {
            return (STATUS & FlagPositions.ZERO) > 0;
        }

        public bool GetInterruptDisableFlag()
        {
            return (STATUS & FlagPositions.INTERRUPT_DISABLE) > 0;
        }

        public bool GetDecimalFlag()
        {
            return (STATUS & FlagPositions.DECIMAL) > 0;
        }

        public bool GetOverflowFlag()
        {
            return (STATUS & FlagPositions.OVERFLOW) > 0;
        }

        public bool GetNegativeFlag()
        {
            return (STATUS & FlagPositions.NEGATIVE) > 0;
        }
    }
}
