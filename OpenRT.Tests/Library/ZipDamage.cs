using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace OpenRT.Tests.Library
{
    /// <summary>Breaks one entry of a zip file in place, the ways a damaged or made-up archive breaks.</summary>
    internal static class ZipDamage
    {
        private static readonly byte[] LocalHeader = { 0x50, 0x4B, 0x03, 0x04 };
        private static readonly byte[] CentralHeader = { 0x50, 0x4B, 0x01, 0x02 };

        /// <summary>Makes the deflated data of <paramref name="entry"/> start with a block type that does not exist.</summary>
        public static void BreakData(string path, string entry)
        {
            byte[] zip = File.ReadAllBytes(path);
            int header = Find(zip, LocalHeader, entry, nameLengthAt: 26, nameAt: 30);
            int extra = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(header + 28));
            zip[header + 30 + Encoding.UTF8.GetByteCount(entry) + extra] = 0x07;
            File.WriteAllBytes(path, zip);
        }

        /// <summary>Makes the archive's list state that <paramref name="entry"/> unpacks to <paramref name="size"/> bytes.</summary>
        public static void StateSize(string path, string entry, uint size)
        {
            byte[] zip = File.ReadAllBytes(path);
            int header = Find(zip, CentralHeader, entry, nameLengthAt: 28, nameAt: 46);
            BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(header + 24), size);
            File.WriteAllBytes(path, zip);
        }

        private static int Find(byte[] zip, byte[] signature, string entry, int nameLengthAt, int nameAt)
        {
            byte[] name = Encoding.UTF8.GetBytes(entry);
            for (int at = 0; at + nameAt + name.Length <= zip.Length; at++)
            {
                if (zip.AsSpan(at, 4).SequenceEqual(signature)
                    && BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at + nameLengthAt)) == name.Length
                    && zip.AsSpan(at + nameAt, name.Length).SequenceEqual(name))
                    return at;
            }
            throw new InvalidOperationException($"No entry called {entry}.");
        }
    }
}
