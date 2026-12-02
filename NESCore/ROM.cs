namespace NESCore
{
    public class InvalidSizeException : Exception;

    public class RomSlice(byte[] rawBytes, bool isReadonly)
    {
        public byte Read(ushort address)
        {
            return rawBytes[address];
        }

        public void Write(ushort address, byte value)
        {
            if (isReadonly)
                return;
            
            rawBytes[address] = value;
        }

        public int Length => rawBytes.Length;
        public bool IsReadonly => isReadonly;

        // Save state: mutable slices (RAM) must persist their contents; read-only ROM
        // slices are reloaded from the .nes file, so nothing to save for them.
        internal byte[] RawBytes => rawBytes;
    }

    /// <summary>
    /// Pageable ROM chip that can be sliced into any arbitrary size
    /// </summary>
    public class SlicedRom
    {
        private readonly List<RomSlice> _roms = [];
        private readonly Dictionary<int, int> _mappings = new();
        private readonly int _sliceSize;
        private readonly bool _isReadonly;
        public int NumberOfBanks => _roms.Count;
        public bool IsReadonly => _isReadonly;

        public SlicedRom(int sliceSizeKb, byte[] rawBytes, bool isReadonly = true)
        {
            _isReadonly = isReadonly;
            _sliceSize = sliceSizeKb * 1024;
            if (rawBytes.Length % _sliceSize != 0)
            {
                throw new InvalidSizeException();
            }
            
            for (var i = 0; i < rawBytes.Length; i+= _sliceSize)
            {
                _roms.Add(new RomSlice(
                    [.. rawBytes.AsSpan(i, sliceSizeKb * 1024)],
                    isReadonly));
                _mappings.Add(i / _sliceSize, i / _sliceSize); // default mappings in the order of the banks
            }
        }

        public byte Read(ushort address)
        {
            var mappingId = (address / _sliceSize) % _mappings.Count;
            var offset = (ushort)(address % _sliceSize);
            var romId = _mappings[mappingId];
            return _roms[romId].Read(offset);
        }
        
        public void Write(ushort address, byte value)
        {
            if (_isReadonly) return;
            
            var mappingId = address / _sliceSize;
            var offset = (ushort)(address % _sliceSize);
            var romId = _mappings[mappingId];
            _roms[romId].Write(offset, value);
        }

        public virtual void Map(byte sliceId, int romId)
        {
            _mappings[sliceId] = romId % _roms.Count;
        }

        public byte LastBankId => (byte)(_roms.Count - 1);

        // Battery-backed SRAM is persisted as a raw byte mirror (see SramStore). A cart's
        // PrgRam is always a single 8 KiB slice, so the whole RAM is _roms[0].
        internal byte[] RawBytes => _roms[0].RawBytes;

        // Save state: bank mappings must be restored (reads resolve banks through them), and
        // writable slices (RAM/CHR-RAM) carry content that is not reloadable from the ROM.
        internal void SaveState(SaveState.StateWriter w)
        {
            w.WriteUInt((uint)_mappings.Count);
            foreach (var sliceId in _mappings.Keys)
            {
                w.WriteUInt((uint)sliceId);
                w.WriteUInt((uint)_mappings[sliceId]);
            }
            foreach (var slice in _roms)
            {
                if (!slice.IsReadonly) w.WriteBytes(slice.RawBytes);
            }
        }

        internal void LoadState(SaveState.StateReader r)
        {
            var count = (int)r.ReadUInt();
            for (var i = 0; i < count; i++)
            {
                var sliceId = (int)r.ReadUInt();
                var romId = (int)r.ReadUInt();
                _mappings[sliceId] = romId;
            }
            foreach (var slice in _roms)
            {
                if (!slice.IsReadonly) r.ReadBytes(slice.Length).CopyTo(slice.RawBytes, 0);
            }
        }
    }

    public class Ram(int sizeKb) : SlicedRom(sizeKb, new byte[sizeKb * 1024], false)
    {
        public override void Map(byte sliceId, int romId)
        {
            // Ram cannot be remapped
        }
    }
}