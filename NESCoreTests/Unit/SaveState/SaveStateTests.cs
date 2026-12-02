using Moq;
using NESCore;
using NESCore.APU;
using NESCore.Cartridge;
using NESCore.CPU;
using NESCore.CPU.Instructions;
using NESCore.Mappers;
using NESCore.PPU;
using NESCore.SaveState;
using Serilog;

// ReSharper disable TemplateIsNotCompileTimeConstantProblem

namespace NESCoreTests.Unit.SaveState
{
    public class SaveStateTests : TestBase
    {
        [Fact]
        public void WriterAndReaderRoundTripAllPrimitives()
        {
            var w = new StateWriter();
            w.Write((byte)0xAB);
            w.Write(true);
            w.Write(false);
            w.WriteUShort(0xBEEF);
            w.WriteUInt(0xDEADBEEF);
            w.WriteInt(-42);
            w.WriteULong(0x1122334455667788);
            w.WriteFloat(3.25f);
            w.WriteDouble(2.718281828);
            w.WriteBytes([1, 2, 3, 4]);
            w.WriteString("hello");

            var r = new StateReader(w.ToArray());
            r.ReadByte().Should().Be(0xAB);
            r.ReadBool().Should().BeTrue();
            r.ReadBool().Should().BeFalse();
            r.ReadUShort().Should().Be(0xBEEF);
            r.ReadUInt().Should().Be(0xDEADBEEF);
            r.ReadInt().Should().Be(-42);
            r.ReadULong().Should().Be(0x1122334455667788);
            r.ReadFloat().Should().Be(3.25f);
            r.ReadDouble().Should().Be(2.718281828);
            r.ReadBytes(4).Should().Equal(1, 2, 3, 4);
            r.ReadString().Should().Be("hello");
            r.AtEnd.Should().BeTrue();
        }

        [Fact]
        public void ReaderThrowsOnTruncatedData()
        {
            var w = new StateWriter();
            w.WriteUInt(0);
            var r = new StateReader(w.ToArray());
            var act = () => r.ReadULong();
            act.Should().Throw<SaveStateCorruptedException>();
        }

        [Fact]
        public void MemoryRoundTripsItsWholeBlock()
        {
            var src = new Memory();
            var rnd = new Random();
            var data = new byte[0x800];
            rnd.NextBytes(data);
            for (ushort i = 0; i < data.Length; i++) src.Write(i, data[i]);

            var w = new StateWriter();
            src.SaveState(w);

            var dst = new Memory();
            dst.LoadState(new StateReader(w.ToArray()));

            for (ushort i = 0; i < data.Length; i++) dst.Read(i).Should().Be(data[i]);
        }

        [Fact]
        public void RegistersRoundTripPreservingStatus()
        {
            var src = new Registers
            {
                PC = 0x8ABC,
                A = 0x11,
                X = 0x22,
                Y = 0x33,
                SP = 0xFA
            };
            src.STATUS = 0x24; // bit 5 (unused) is force-set on read; store raw

            var w = new StateWriter();
            src.SaveState(w);

            var dst = new Registers();
            dst.LoadState(new StateReader(w.ToArray()));

            dst.PC.Should().Be(0x8ABC);
            dst.A.Should().Be(0x11);
            dst.X.Should().Be(0x22);
            dst.Y.Should().Be(0x33);
            dst.SP.Should().Be(0xFA);
            dst.STATUS.Should().Be(src.STATUS);
        }

        [Fact]
        public void SlicedRomRoundTripsMappingsAndRamContent()
        {
            // Writable CHR-RAM: content must survive the round trip.
            var chr = new SlicedRom(8, new byte[16 * 1024], false);
            chr.Map(0, 1); // remap slice 0 to bank 1
            chr.Write(0, 0x5A);
            chr.Write(100, 0xC3);

            var w = new StateWriter();
            chr.SaveState(w);

            var restored = new SlicedRom(8, new byte[16 * 1024], false);
            restored.LoadState(new StateReader(w.ToArray()));

            // Same remap and same RAM contents on the restored instance.
            restored.Read(0).Should().Be(0x5A);
            restored.Read(100).Should().Be(0xC3);
            // Slice 0 was remapped to bank 1, so reading slice 1 (bank 1) shows the same data.
            restored.Read(8 * 1024).Should().Be(0x5A);
        }

        [Fact]
        public void PpuRegistersRoundTrip()
        {
            var src = new PPURegisters { Status = 0xE0, Control = 0x98, OAMAddress = 0x40, Mask = 0x1A };
            var w = new StateWriter();
            src.SaveState(w);

            var dst = new PPURegisters();
            dst.LoadState(new StateReader(w.ToArray()));

            dst.Status.Should().Be(0xE0);
            dst.Control.Should().Be(0x98);
            dst.OAMAddress.Should().Be(0x40);
            dst.Mask.Should().Be(0x1A);
        }

        [Fact]
        public void FullContextRoundTripsThroughAFile()
        {
            var ctxA = BuildContext();
            // Dirty some state that the manager does not own but the components do.
            ctxA.Registers.PC = 0xC0DE;
            ctxA.Registers.A = 0x77;
            ctxA.Memory.Write(0x300, 0x42);
            ctxA.PpuMemory.OamWrite(5, 0x99);
            ctxA.Controller1.PressKey(IController.Keys.A);

            var path = Path.Combine(Path.GetTempPath(), $"robotnes_savestate_{Guid.NewGuid():N}.rns");
            try
            {
                SaveStateManager.Save(path, ctxA);
                File.Exists(path).Should().BeTrue();

                var ctxB = BuildContext();
                SaveStateManager.Load(path, ctxB);

                ctxB.Registers.PC.Should().Be(0xC0DE);
                ctxB.Registers.A.Should().Be(0x77);
                ctxB.Memory.Read(0x300).Should().Be(0x42);
                ctxB.PpuMemory.OamRead(5).Should().Be(0x99);
                // Controller: strobe re-latches the (restored) button state into the shift
                // register, so the first read must return the pressed A button.
                ctxB.Controller1.StrobeWrite(1);
                ctxB.Controller1.ReadNextButton().Should().Be(1);
                ctxB.Controller1.StrobeWrite(0);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void LoadRejectsForeignRomFingerprint()
        {
            var ctxA = BuildContext("game-a.nes");
            var path = Path.Combine(Path.GetTempPath(), $"robotnes_savestate_{Guid.NewGuid():N}.rns");
            try
            {
                SaveStateManager.Save(path, ctxA);

                var ctxB = BuildContext("game-b.nes"); // different file name -> different hash
                var act = () => SaveStateManager.Load(path, ctxB);
                act.Should().Throw<SaveStateRomMismatchException>();
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void LoadRejectsGarbageFile()
        {
            var path = Path.Combine(Path.GetTempPath(), $"robotnes_garbage_{Guid.NewGuid():N}.rns");
            File.WriteAllBytes(path, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15]);
            try
            {
                var ctx = BuildContext();
                var act = () => SaveStateManager.Load(path, ctx);
                act.Should().Throw<SaveStateCorruptedException>();
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ---- Battery-backed SRAM persistence ----

        [Fact]
        public void NonBatteryCartNeverPersistsSram()
        {
            var ctx = BuildContext(battery: false); // BuildContext default: no battery
            var path = SramStore.PathFor(ctx);
            try
            {
                SramStore.HasPersistentSram(ctx).Should().BeFalse();
                SramStore.FlushIfChanged(ctx, null).Should().BeNull();
                File.Exists(path).Should().BeFalse();
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void FlushTwiceWritesDiskOnlyOnce()
        {
            var ctx = BuildContext(battery: true);
            var path = SramStore.PathFor(ctx);
            try
            {
                ctx.Mapper.PrgRam!.RawBytes[0] = 0xAB;
                ctx.Mapper.PrgRam.RawBytes[10] = 0xCD;

                var afterFirst = SramStore.FlushIfChanged(ctx, null);
                File.Exists(path).Should().BeTrue();
                File.ReadAllBytes(path)[0].Should().Be(0xAB);

                // No change since the returned snapshot => must not touch the disk.
                var stamp = File.GetLastWriteTimeUtc(path);
                var afterSecond = SramStore.FlushIfChanged(ctx, afterFirst);
                File.GetLastWriteTimeUtc(path).Should().Be(stamp);
                ReferenceEquals(afterSecond, afterFirst).Should().BeTrue();
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Fact]
        public void SramPersistsAcrossReload()
        {
            var name = $"robotnes_sramtest_{Guid.NewGuid():N}.nes";
            var ctxA = BuildContext(romPath: name, battery: true);
            var path = SramStore.PathFor(ctxA);
            try
            {
                ctxA.Mapper.PrgRam!.RawBytes[100] = 0x5A;
                SramStore.FlushIfChanged(ctxA, null);
                File.Exists(path).Should().BeTrue();

                // A fresh machine built from the same ROM restores SRAM before it runs.
                var ctxB = BuildContext(romPath: name, battery: true);
                ctxB.Mapper.PrgRam!.RawBytes[100].Should().Be(0); // zeroed on construct
                SramStore.LoadInto(ctxB);
                ctxB.Mapper.PrgRam.RawBytes[100].Should().Be(0x5A);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        // Builds a minimal but real component graph (Mapper0 cartridge) so the manager has
        // concrete instances to serialize. Mirrors how NesSystem wires things up.
        private SaveStateContext BuildContext(string romPath = "test-rom.nes", bool battery = false)
        {
            // A hand-built 16-byte iNES header: magic, 2x 16K PRG banks, 1x 8K CHR bank,
            // flags6 (mapper 0, vertical mirroring, battery when requested)/7 = 0.
            var headerBytes = new byte[16];
            headerBytes[0] = (byte)'N';
            headerBytes[1] = (byte)'E';
            headerBytes[2] = (byte)'S';
            headerBytes[3] = 0x1A;
            headerBytes[4] = 2; // 16K PRG banks
            headerBytes[5] = 1; // 8K CHR banks
            headerBytes[6] = (byte)(battery ? 0x02 : 0x00); // bit1 = BATTERY_RAM present
            var header = new CartridgeHeader(headerBytes);

            var prg = new SlicedRom(16, new byte[32 * 1024]);
            var chr = new SlicedRom(8, new byte[8 * 1024]);
            var mapper = new Mapper0(prg, chr, Mock.Of<ILogger>(), header);
            var cartridge = new Cartridge(header, mapper);

            var controller1 = new Controller(_logger);
            var controller2 = new Controller(_logger);
            var apu = new Apu(_logger);
            var memory = new Memory();
            var ppuRegisters = new PPURegisters();
            var ppuMemory = new PpuMemory(cartridge, ppuRegisters, _logger);
            var ppu = new Ppu(ppuRegisters, ppuMemory, cartridge, _logger);
            var bus = new Bus(cartridge, memory, ppu, controller1, controller2, apu, _logger);
            var registers = new Registers();
            var cpu = new Cpu(bus, registers, new CpuInstructions().InstructionSet, _logger);

            return new SaveStateContext(romPath, cartridge, header, registers, cpu, bus, memory, ppu, ppuMemory, apu,
                controller1, controller2, mapper);
        }
    }
}
