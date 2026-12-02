using NESCore.Cartridge;

namespace NESCore.SaveState;

/// <summary>
/// Battery-backed SRAM persistence: a raw byte-mirror of the cart's PRG-RAM ($6000-$7FFF)
/// saved next to the save-state slots and reloaded when the ROM is opened. Unlike a save
/// state (a full machine snapshot), this mirrors only the battery RAM and persists across
/// separate sessions and ROM reloads, the way a real cartridge's battery-backed SRAM does.
///
/// The file is deliberately headerless: SRAM is only ever flushed single-threaded at a safe
/// point (the emulation thread at VBlank, or on the UI thread after the emu thread has
/// stopped), so there is no torn-read risk that would require version/hash guards. A file
/// whose length does not match the cart's SRAM size is ignored rather than applied.
/// </summary>
public static class SramStore
{
    private const string SavesDirectory = "saves";

    /// <summary>
    /// True when this cart exposes persistent battery RAM (BatteryRAM flag set and a PrgRam
    /// present). Non-battery carts never touch disk.
    /// </summary>
    public static bool HasPersistentSram(SaveStateContext ctx) =>
        ctx.Cartridge.Header.FLAGS.BatteryRAM == BATTERY_RAM.PRESENT && ctx.Mapper.PrgRam is not null;

    public static string PathFor(SaveStateContext ctx)
    {
        var safe = string.Join("_", Path.GetFileName(ctx.RomPath).Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(SavesDirectory, safe + ".sram");
    }

    /// <summary>
    /// Restore the SRAM sidecar into the cart's PRG-RAM. Must be called before the machine
    /// runs. A missing (or wrong-sized) file is a silent no-op, leaving RAM zeroed for a first play.
    /// </summary>
    public static void LoadInto(SaveStateContext ctx)
    {
        if (!HasPersistentSram(ctx)) return;
        var path = PathFor(ctx);
        if (!File.Exists(path)) return;

        var bytes = File.ReadAllBytes(path);
        var ram = ctx.Mapper.PrgRam!.RawBytes;
        if (bytes.Length != ram.Length) return; // size mismatch: ignore rather than corrupt
        bytes.CopyTo(ram, 0);
    }

    /// <summary>
    /// Write the SRAM to disk only when it differs from <paramref name="lastFlushed"/>.
    /// Returns the freshly-flushed bytes so the caller can cache them for the next compare,
    /// or the unchanged <paramref name="lastFlushed"/> when nothing was written (or SRAM is
    /// not persistent, in which case <paramref name="lastFlushed"/> is returned untouched).
    /// Compare-before-write makes this idempotent, so it can be called liberally.
    /// </summary>
    public static byte[]? FlushIfChanged(SaveStateContext ctx, byte[]? lastFlushed)
    {
        if (!HasPersistentSram(ctx)) return lastFlushed;
        var ram = ctx.Mapper.PrgRam!.RawBytes;
        if (lastFlushed is not null && lastFlushed.AsSpan().SequenceEqual(ram))
            return lastFlushed; // nothing changed since last flush: no disk write

        var path = PathFor(ctx);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, ram);
        return [.. ram];
    }
}