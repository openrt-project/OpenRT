using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// The state of a library at one moment. Two are equal only when osu! saved nothing in between. The text can be kept and
    /// compared after a restart.
    /// </summary>
    public readonly record struct LazerMark(string Text);

    /// <summary>
    /// osu!'s database as OpenRT treats it: a file that osu! may change, replace or delete at any time. It is never opened as a
    /// database, because a second program inside it keeps osu! from tidying it up, and osu! deletes a database it cannot open
    /// and starts with an empty one.
    /// </summary>
    internal static class LiveDatabase
    {
        /// <summary>Header bytes: two positions, the letters "T-DB", two file formats, and which position and format count.</summary>
        public const int HeaderBytes = 24;

        public const int MaxTries = 40;
        public const int PauseMs = 120;

        // Far above any real library (30,000 sets take 160 MiB); it keeps a made-up file from filling the disk.
        private const long MaxBytes = 4L * 1024 * 1024 * 1024;

        private const int BlockBytes = 1024 * 1024;

        // The newest array holds ten or so numbers of up to eight bytes.
        private const int MaxNewestBytes = 136;

        /// <summary>
        /// The state of the database now. It takes the header, the length, and the array the header points to, which holds the
        /// number of the last save: header and length alone can be the same again after two saves.
        /// </summary>
        /// <exception cref="IOException">The file is not there or cannot be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
        public static LazerMark Mark(string database)
        {
            using FileStream stream = SongFiles.OpenShared(database);
            return Mark(stream.SafeFileHandle, RandomAccess.GetLength(stream.SafeFileHandle));
        }

        /// <summary>
        /// Copies the database to <paramref name="copy"/> until one copy holds exactly one state of it, and returns that state;
        /// null when osu! saved during every try.
        /// </summary>
        /// <param name="pause">Waits between two tries; null waits <see cref="PauseMs"/>.</param>
        /// <param name="copied">Told the bytes copied so far, after each block.</param>
        /// <exception cref="IOException">The last try could not read the database or write the copy.</exception>
        /// <exception cref="UnauthorizedAccessException">The database may not be read, or the copy not be written.</exception>
        /// <exception cref="InvalidDataException">The file is too large to be a library.</exception>
        public static LazerMark? Copy(string database, string copy, CancellationToken cancel, Action? pause = null, Action<long>? copied = null)
        {
            pause ??= () => cancel.WaitHandle.WaitOne(PauseMs);
            cancel.ThrowIfCancellationRequested();
            using var target = new FileStream(copy, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0);
            bool writing = false;
            for (int attempt = 1; ; attempt++)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    if (CopyOnce(database, target, copied, ref writing, cancel) is { } mark) return mark;
                    if (attempt == MaxTries) return null;
                }
                // osu! replaces the file when it tidies it up, and for a moment there is none. A full drive does not pass so soon.
                catch (Exception ex) when (!writing && attempt < MaxTries && (ex is IOException || ex is UnauthorizedAccessException))
                {
                }
                pause();
            }
        }

        /// <param name="writing">Left true when it is the copy that failed, not the database.</param>
        private static LazerMark? CopyOnce(string database, FileStream target, Action<long>? copied, ref bool writing, CancellationToken cancel)
        {
            LazerMark before;
            using (FileStream source = SongFiles.OpenShared(database))
            {
                SafeFileHandle handle = source.SafeFileHandle;
                long length = RandomAccess.GetLength(handle);
                if (length > MaxBytes) throw new InvalidDataException("ERR_OSU_LAZER_TOO_LARGE: the database is larger than any library");
                before = Mark(handle, length);

                writing = true;
                target.Position = 0;
                writing = false;
                var block = new byte[BlockBytes];
                for (long at = 0; at < length;)
                {
                    cancel.ThrowIfCancellationRequested();
                    int read = RandomAccess.Read(handle, block.AsSpan(0, (int)Math.Min(BlockBytes, length - at)), at);
                    if (read == 0) return null;
                    writing = true;
                    target.Write(block, 0, read);
                    writing = false;
                    at += read;
                    copied?.Invoke(at);
                }
                // An earlier try can have written more.
                writing = true;
                target.SetLength(length);
                writing = false;
            }

            // Opened by its name again, because a tidied database is another file with the same name.
            return Mark(database) == before ? before : null;
        }

        /// <param name="length">The length of the file a moment ago; it may have grown or shrunk since.</param>
        internal static LazerMark Mark(SafeFileHandle file, long length)
        {
            Span<byte> header = stackalloc byte[HeaderBytes];
            header = header[..RandomAccess.Read(file, header, 0)];
            return new LazerMark($"{length}-{Convert.ToHexStringLower(header)}-{Convert.ToHexStringLower(Newest(file, header, length))}");
        }

        /// <summary>The array with the number of the last save, or nothing when the file is no database.</summary>
        private static byte[] Newest(SafeFileHandle file, ReadOnlySpan<byte> header, long length)
        {
            if (header.Length < HeaderBytes || length < HeaderBytes) return [];
            ulong position = BinaryPrimitives.ReadUInt64LittleEndian(header[((header[23] & 1) * 8)..]);
            if (position == ulong.MaxValue && length >= HeaderBytes + 16)
            {
                // A tidied file that nobody has opened since holds the position at its end.
                Span<byte> end = stackalloc byte[8];
                if (RandomAccess.Read(file, end, length - 16) < end.Length) return [];
                position = BinaryPrimitives.ReadUInt64LittleEndian(end);
            }
            if (position == 0 || position > (ulong)(length - 8)) return [];

            Span<byte> array = stackalloc byte[MaxNewestBytes];
            array = array[..RandomAccess.Read(file, array, (long)position)];
            if (array.Length < 8) return [];

            // Not a byte beyond the array: the space behind it can be free, and a save that is not finished writes there.
            int bitsEach = (1 << (array[4] & 7)) >> 1;
            long count = array[5] << 16 | array[6] << 8 | array[7];
            return array[..(int)Math.Min(array.Length, 8 + (count * bitsEach + 7) / 8)].ToArray();
        }
    }
}
