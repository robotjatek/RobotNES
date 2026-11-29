namespace NESCore.PPU;

/// <summary>
/// Prefetches the sprites for the next scanline and draws the sprites for the current scanline into a temporary buffer
/// Ticks on the visible scanlines only, hence there are no sprites on the first scanline
/// </summary>
public class SpriteEvaluator2
{
    public record struct SpritePixelData(Ppu.Color? PixelColor, bool BehindBackground, bool Zero = false);
    public SpritePixelData[] SpriteScanlineBuffer { get; } = new SpritePixelData[256];
    
    private IPPURegisters _registers;
    private IPPUMemory _memory;
    
    private byte[] _secondaryOam = new byte[8 * 4]; // 8 sprites per scanline
    private byte _latch; // Temporary variable used during sprite eval. Reading 2004 during sprite evaluation will return 0xFF;

    public SpriteEvaluator2(IPPURegisters registers, IPPUMemory ppuMemory)
    {
        _registers = registers;
        _memory = ppuMemory;
    }
    
    public void Tick(uint scanline, uint cycle)
    {
        var isPrerender = scanline == 261;
        if (isPrerender) return; // NO-OP during pre-render

        // TODO: im gonna need a proper state machine pattern here: IState, enter(), exit(), changeState()
        if (cycle is >= 1 and <= 64)
        {
            ClearSecondaryOam(cycle);
        }
    }

    private void ClearSecondaryOam(uint cycle)
    {
        if (cycle % 2 == 1)
        {
            _latch = 0xFF; // TODO: reading 2004
        }
        else
        {
            var index = (cycle - 1) / 2;
            _secondaryOam[index] = _latch;
        }
    }
}