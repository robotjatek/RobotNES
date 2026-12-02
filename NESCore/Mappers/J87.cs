using NESCore.Cartridge;
using Serilog;

namespace NESCore.Mappers;

public class J87 : IMapper
{
    public int Id => 87;
    
    public SlicedRom Chr { get; }
    public Ram? PrgRam => null; // No WRAM
    private readonly SlicedRom _prg;
    private readonly ICartridgeHeader _cartridgeHeader;
    private readonly ILogger _logger;

    public J87(SlicedRom prgRoms, SlicedRom chr, ICartridgeHeader header, ILogger logger)
    {
        _logger = logger;
        _cartridgeHeader = header;
        _prg = prgRoms;
        Chr = chr;
        Chr.Map(0, Chr.LastBankId);
        
        if (prgRoms.NumberOfBanks == 1)
        {
            _prg.Map(0,  0);
            _prg.Map(1, 0);
        }
        else
        {
            _prg.Map(0, 0);
            _prg.Map(1, prgRoms.LastBankId);
        }
    }
    
    public bool TryRead(ushort address, out byte value)
    {
        switch (address)
        {
            case >= 0x8000:
                value = _prg.Read((ushort)(address - 0x8000));
                return true;
            default:
                value = 0;
                return false;
        }
    }

    public void Write(ushort address, byte value)
    {
        switch (address)
        {
            case >= 0x8000:
                _prg.Write((ushort)(address - 0x8000), value);
                break;
            case >=0x6000:
                ChangeChr(value);
                break;
            default:
                _logger.Warning("Unsupported write to CART: {Address:X}:{Value:X}", address, value);
                break;
        }
    }

    private void ChangeChr(byte value)
    {
        // Bank Select ($6000-$7FFF)
        // 7  bit  0
        // ---- ----
        //     xxxx xxLH
        //            ||
        //            |+- High CHR bit
        //            +-- Low CHR bit
        var bankId = ((value & 0b10) >> 1) | ((value & 0b01) << 1);
        Chr.Map(0, bankId);
    }
    
    public IMapper.MirroringMode GetMirroring()
    {
        if (_cartridgeHeader.FLAGS.FourScreenMirroring == FOUR_SCREEN_MIRRORING.ENABLED)
        {
            return IMapper.MirroringMode.FourScreen;
        }

        return _cartridgeHeader.FLAGS.Mirroring switch
        {
            MIRRORING.HORIZONTAL => IMapper.MirroringMode.Horizontal,
            MIRRORING.VERTICAL => IMapper.MirroringMode.Vertical,
            _ => throw new Exception("Unsupported mirroring mode.")
        };
    }

    public void SaveState(SaveState.StateWriter w)
    {
        Chr.SaveState(w);
        _prg.SaveState(w);
    }

    public void LoadState(SaveState.StateReader r)
    {
        Chr.LoadState(r);
        _prg.LoadState(r);
    }
}