using System.Buffers.Binary;
using System.Text;

namespace OpenRT.Judge.CaseMaking
{
    /// <summary>
    /// Writes a zip archive that is the same bytes on every system: entries stored as they are, in the order given, with one
    /// fixed date. <see cref="System.IO.Compression.ZipArchive"/> writes the date and the system it runs on, and compresses
    /// differently between systems.
    /// </summary>
    internal static class StoredZip
    {
        private const uint LocalHeader = 0x04034b50;
        private const uint CentralHeader = 0x02014b50;
        private const uint EndOfCentralDirectory = 0x06054b50;
        private const ushort Version = 20;
        // The "language encoding" flag: names are UTF-8.
        private const ushort Flags = 0x0800;
        // 1980-01-01 in the date form of MS-DOS, the earliest a zip can state.
        private const ushort Date = 0x0021;

        public static byte[] Pack(params (string Name, byte[] Data)[] entries)
        {
            var archive = new MemoryStream();
            var directory = new MemoryStream();
            foreach (var (name, data) in entries)
            {
                byte[] nameBytes = Encoding.UTF8.GetBytes(name);
                uint crc = Crc32(data);
                uint offset = (uint)archive.Length;

                U32(archive, LocalHeader);
                U16(archive, Version);
                Common(archive, crc, data.Length, nameBytes.Length);
                archive.Write(nameBytes);
                archive.Write(data);

                U32(directory, CentralHeader);
                U16(directory, Version);
                U16(directory, Version);
                Common(directory, crc, data.Length, nameBytes.Length);
                U16(directory, 0); // comment length
                U16(directory, 0); // disk number
                U16(directory, 0); // internal attributes
                U32(directory, 0); // external attributes
                U32(directory, offset);
                directory.Write(nameBytes);
            }

            uint directoryOffset = (uint)archive.Length;
            directory.WriteTo(archive);
            U32(archive, EndOfCentralDirectory);
            U16(archive, 0);
            U16(archive, 0);
            U16(archive, (ushort)entries.Length);
            U16(archive, (ushort)entries.Length);
            U32(archive, (uint)directory.Length);
            U32(archive, directoryOffset);
            U16(archive, 0);
            return archive.ToArray();
        }

        // The fields a local header and a directory entry share, from the flags to the length of the extra field.
        private static void Common(Stream stream, uint crc, int length, int nameLength)
        {
            U16(stream, Flags);
            U16(stream, 0); // stored
            U16(stream, 0); // time
            U16(stream, Date);
            U32(stream, crc);
            U32(stream, (uint)length);
            U32(stream, (uint)length);
            U16(stream, (ushort)nameLength);
            U16(stream, 0); // extra field length
        }

        // CRC-32 as the zip format defines it (ISO 3309), a bit at a time: the entries of a case are small.
        private static uint Crc32(byte[] data)
        {
            uint crc = uint.MaxValue;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
            return ~crc;
        }

        private static void U16(Stream stream, ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            stream.Write(bytes);
        }

        private static void U32(Stream stream, uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            stream.Write(bytes);
        }
    }
}
