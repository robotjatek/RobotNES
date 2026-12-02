using NESCore.APU;
using NESCore.Cartridge;
using NESCore.CPU;
using NESCore.Mappers;
using NESCore.PPU;

namespace NESCore.SaveState;

/// <summary>
/// Everything the save-state layer needs to reach a running machine. NesSystem builds one
/// of these after construction so the (internal) Save/LoadState plumbing stays inside NESCore.
/// Concrete component types are used throughout so the internal per-component Save/LoadState
/// methods resolve (they are not declared on the public interfaces).
/// </summary>
public sealed class SaveStateContext(
    string romPath,
    ICartridge cartridge,
    ICartridgeHeader header,
    Registers registers,
    Cpu cpu,
    Bus bus,
    Memory memory,
    Ppu ppu,
    PpuMemory ppuMemory,
    Apu apu,
    Controller controller1,
    Controller controller2,
    IMapper mapper)
{
    public string RomPath { get; } = romPath;
    // Cartridge carries the header flags (battery presence) needed to gate SRAM persistence.
    internal ICartridge Cartridge { get; } = cartridge;
    internal Registers Registers { get; } = registers;
    internal Cpu Cpu { get; } = cpu;
    internal Bus Bus { get; } = bus;
    internal Memory Memory { get; } = memory;
    internal Ppu Ppu { get; } = ppu;
    internal PpuMemory PpuMemory { get; } = ppuMemory;
    internal Apu Apu { get; } = apu;
    internal Controller Controller1 { get; } = controller1;
    internal Controller Controller2 { get; } = controller2;
    internal IMapper Mapper { get; } = mapper;

    public uint RomHash { get; } = SaveStateManager.Fingerprint(romPath, header);
}

/// <summary>
/// Serializes the full machine state to/from a versioned, ROM-fingerprinted binary file.
/// Sections are written in a fixed order that matches <see cref="Load"/> exactly. The
/// header carries a format version and a ROM fingerprint so loading a slot recorded under
/// a different game (or a newer format) is rejected instead of restoring inconsistent state.
/// </summary>
public static class SaveStateManager
{
    private const uint Magic = 0x56534E52; // "RNSV" big-endian bytes spell R N S V
    private const uint FormatVersion = 1;

    internal static void Save(string path, SaveStateContext ctx)
    {
        var w = new StateWriter();
        w.WriteUInt(Magic);
        w.WriteUInt(FormatVersion);
        w.WriteUInt(ctx.RomHash);

        // Section order MUST match Load.
        ctx.Registers.SaveState(w);
        ctx.Cpu.SaveState(w);
        ctx.Bus.SaveState(w);
        ctx.Memory.SaveState(w);
        ctx.Ppu.SaveState(w);
        ctx.PpuMemory.SaveState(w);
        ctx.Apu.SaveState(w);
        ctx.Controller1.SaveState(w);
        ctx.Controller2.SaveState(w);
        ctx.Mapper.SaveState(w);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (directory is not null) Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, w.ToArray());
    }

    internal static void Load(string path, SaveStateContext ctx)
    {
        var r = new StateReader(File.ReadAllBytes(path));

        if (r.ReadUInt() != Magic)
            throw new SaveStateCorruptedException("Not a RobotNES save state (bad magic).");

        var version = r.ReadUInt();
        if (version > FormatVersion)
            throw new SaveStateVersionException(
                $"Save state format v{version} is newer than this build (v{FormatVersion}).");

        var romHash = r.ReadUInt();
        if (romHash != ctx.RomHash)
            throw new SaveStateRomMismatchException("This save state belongs to a different ROM.");

        // Section order MUST match Save.
        ctx.Registers.LoadState(r);
        ctx.Cpu.LoadState(r);
        ctx.Bus.LoadState(r);
        ctx.Memory.LoadState(r);
        ctx.Ppu.LoadState(r);
        ctx.PpuMemory.LoadState(r);
        ctx.Apu.LoadState(r);
        ctx.Controller1.LoadState(r);
        ctx.Controller2.LoadState(r);
        ctx.Mapper.LoadState(r);
    }

    /// <summary>
    /// FNV-1a fingerprint of the loaded ROM identity (file name + mapper id + bank sizes),
    /// used to reject loading a save recorded for a different game.
    /// </summary>
    internal static uint Fingerprint(string romPath, ICartridgeHeader header)
    {
        var s = $"{Path.GetFileName(romPath)}|{header.MapperID}|{header.NumberOf16kROMBanks}|{header.NumberOf8kVROMBanks}";
        const uint offset = 2166136261;
        const uint prime = 16777619;
        var hash = offset;
        foreach (var c in s)
        {
            hash ^= c;
            hash *= prime;
        }
        return hash;
    }
}
