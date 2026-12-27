using System;
using System.Collections.Generic;
using System.IO;

namespace OpenRT.Library
{
    /// <summary>
    /// How far a scan of the library has come. <paramref name="Found"/> and <paramref name="Done"/> count songs and only
    /// grow during one scan; <paramref name="Found"/> is the total once <paramref name="Searching"/> is false.
    /// <paramref name="Current"/> names the song read last. <paramref name="Folders"/> holds the same numbers for each
    /// folder the player added, by its path.
    /// </summary>
    public sealed record LibraryProgress(
        int Found,
        int Done,
        bool Searching,
        string Current,
        IReadOnlyDictionary<string, FolderProgress> Folders)
    {
        public static LibraryProgress Start { get; } =
            new(0, 0, Searching: true, "", new Dictionary<string, FolderProgress>(StringComparer.Ordinal));
    }

    /// <summary>
    /// One added folder in a scan. <paramref name="NotSearched"/> counts the folders inside it that were left out: they
    /// lie deeper than the search goes, or they cannot be read.
    /// </summary>
    public readonly record struct FolderProgress(int Found, int Done, bool Searching, int NotSearched);
}
