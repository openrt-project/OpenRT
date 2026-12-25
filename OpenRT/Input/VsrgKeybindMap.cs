using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>Side of the playfield where scratch lane(s) are positioned visually.</summary>
    public enum ScratchSide : byte
    {
        Left = 0,
        Right = 1
    }

    /// <summary>Primary and optional alternate key binding for a single VSRG lane.</summary>
    public readonly record struct VsrgLaneBinding(Key PrimaryKey, Key? AlternateKey = null);

    /// <summary>
    /// Per-keymode VSRG lane keybindings supporting 1..18 lanes, optional dual-key bindings per lane
    /// (for alternating scratch presses or secondary keys), O(1) key-to-column lookup, duplicate rejection,
    /// and visual left-to-right scratch ordering.
    /// </summary>
    public sealed class VsrgKeybindMap
    {
        private static readonly Key[] FallbackNormalPool =
        {
            Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon,
            Key.Q, Key.W, Key.E, Key.R, Key.U, Key.I, Key.O, Key.P
        };

        // Scratch lanes take these in lane order; the first two may get the key beside the home row instead
        // (see DefaultScratchBinding).
        private static readonly VsrgLaneBinding[] ScratchPool =
        {
            new(Key.ShiftLeft, Key.ControlLeft),
            new(Key.ShiftRight, Key.ControlRight),
            new(Key.Keypad0), new(Key.Keypad1), new(Key.Keypad2), new(Key.Keypad3),
            new(Key.Keypad4), new(Key.Keypad5), new(Key.Keypad6), new(Key.Keypad7),
            new(Key.Keypad8), new(Key.Keypad9),
            new(Key.KeypadDivide), new(Key.KeypadMultiply),
            new(Key.Left), new(Key.Right), new(Key.Up), new(Key.Down)
        };

        private readonly VsrgLaneBinding[] bindings;
        private readonly Dictionary<Key, byte> keyToColumn = new();

        public KeymodeKey Keymode { get; }
        public int KeyCount => Keymode.KeyCount;
        public ulong ScratchMask => Keymode.ScratchMask;
        public ScratchSide ScratchSide { get; set; }
        public IReadOnlyList<VsrgLaneBinding> Bindings => Array.AsReadOnly(bindings);

        public VsrgKeybindMap(
            KeymodeKey keymode,
            IReadOnlyList<VsrgLaneBinding> bindings,
            ScratchSide scratchSide = ScratchSide.Left)
        {
            ValidateKeymode(keymode);
            ArgumentNullException.ThrowIfNull(bindings);
            if (bindings.Count != keymode.KeyCount)
                throw new ArgumentException($"ERR_VSRG_KEYBIND_COUNT: expected {keymode.KeyCount} bindings, got {bindings.Count}.", nameof(bindings));

            Keymode = keymode;
            ScratchSide = scratchSide;
            this.bindings = new VsrgLaneBinding[keymode.KeyCount];

            for (int col = 0; col < keymode.KeyCount; col++)
            {
                VsrgLaneBinding lane = bindings[col];
                if (!VsrgLaneKeyBindPolicy.IsAllowedKey(lane.PrimaryKey))
                    throw new ArgumentException($"ERR_VSRG_KEYBIND_DISALLOWED: lane {col} primary key '{lane.PrimaryKey}' is not bindable.", nameof(bindings));
                if (!keyToColumn.TryAdd(lane.PrimaryKey, (byte)col))
                    throw new ArgumentException($"ERR_VSRG_KEYBIND_DUPLICATE: key '{lane.PrimaryKey}' is bound to more than one lane.", nameof(bindings));

                if (lane.AlternateKey is Key alt)
                {
                    if (!VsrgLaneKeyBindPolicy.IsAllowedKey(alt))
                        throw new ArgumentException($"ERR_VSRG_KEYBIND_DISALLOWED: lane {col} alternate key '{alt}' is not bindable.", nameof(bindings));
                    if (!keyToColumn.TryAdd(alt, (byte)col))
                        throw new ArgumentException($"ERR_VSRG_KEYBIND_DUPLICATE: key '{alt}' is bound to more than one lane.", nameof(bindings));
                }

                this.bindings[col] = lane;
            }
        }

        /// <summary>
        /// Creates a conflict-free default binding map for <paramref name="keymode"/>. A lone scratch lane is played with A
        /// or ; by <paramref name="scratchSide"/>, and two with one of them each, where the normal lanes leave the key free.
        /// </summary>
        public static VsrgKeybindMap CreateDefault(KeymodeKey keymode, ScratchSide scratchSide = ScratchSide.Left)
        {
            ValidateKeymode(keymode);
            int keyCount = keymode.KeyCount;
            ulong scratchMask = keymode.ScratchMask;

            int scratchCount = keymode.ScratchCount;
            int normalCount = keyCount - scratchCount;
            Key[] normalKeys = GetDefaultNormalKeys(normalCount);

            var defaults = new VsrgLaneBinding[keyCount];
            int normalIdx = 0;
            int scratchIdx = 0;

            for (int col = 0; col < keyCount; col++)
            {
                bool isScratch = ((scratchMask >> col) & 1UL) != 0UL;
                if (isScratch)
                    defaults[col] = DefaultScratchBinding(scratchIdx++, scratchCount, scratchSide, normalKeys);
                else
                    defaults[col] = new VsrgLaneBinding(normalKeys[normalIdx++]);
            }

            return new VsrgKeybindMap(keymode, defaults, scratchSide);
        }

        /// <summary>Creates a conflict-free default binding map for a VSRG lane count and optional scratch bitmask.</summary>
        public static VsrgKeybindMap CreateDefault(int keyCount, ulong scratchMask = 0UL, ScratchSide scratchSide = ScratchSide.Left) =>
            CreateDefault(KeymodeKey.Vsrg(keyCount, scratchMask), scratchSide);

        /// <summary>Gets the binding for zero-based logical lane <paramref name="column"/>.</summary>
        public VsrgLaneBinding GetBinding(int column)
        {
            ValidateColumn(column);
            return bindings[column];
        }

        /// <summary>Resolves either a lane's primary or alternate key to its logical column in O(1).</summary>
        public bool TryResolveColumn(Key key, out byte column) => keyToColumn.TryGetValue(key, out column);

        /// <summary>
        /// Updates the primary key for <paramref name="column"/> after validating via <see cref="VsrgLaneKeyBindPolicy"/>.
        /// Rejects disallowed keys and duplicates across all lanes (including this lane's alternate key).
        /// </summary>
        public bool TrySetPrimary(int column, Key key, out string? error)
        {
            ValidateColumn(column);
            VsrgLaneBinding current = bindings[column];
            if (current.PrimaryKey == key)
            {
                error = null;
                return true;
            }

            VsrgLaneKeyBindPolicy policy = CreatePolicyForLane(column, isAlternate: false);
            if (!policy.IsBindable(key, out error))
                return false;

            keyToColumn.Remove(current.PrimaryKey);
            bindings[column] = current with { PrimaryKey = key };
            keyToColumn[key] = (byte)column;
            error = null;
            return true;
        }

        /// <summary>
        /// Updates or clears the alternate key for <paramref name="column"/> after validating via
        /// <see cref="VsrgLaneKeyBindPolicy"/>. Passing null clears the alternate key.
        /// </summary>
        public bool TrySetAlternate(int column, Key? key, out string? error)
        {
            ValidateColumn(column);
            VsrgLaneBinding current = bindings[column];
            if (current.AlternateKey == key)
            {
                error = null;
                return true;
            }

            if (key is null)
            {
                if (current.AlternateKey is Key oldAlt)
                    keyToColumn.Remove(oldAlt);
                bindings[column] = current with { AlternateKey = null };
                error = null;
                return true;
            }

            Key newKey = key.Value;
            VsrgLaneKeyBindPolicy policy = CreatePolicyForLane(column, isAlternate: true);
            if (!policy.IsBindable(newKey, out error))
                return false;

            if (current.AlternateKey is Key prevAlt)
                keyToColumn.Remove(prevAlt);
            bindings[column] = current with { AlternateKey = newKey };
            keyToColumn[newKey] = (byte)column;
            error = null;
            return true;
        }

        /// <summary>
        /// Builds a <see cref="VsrgLaneKeyBindPolicy"/> for a specific lane slot (primary or alternate) that permits
        /// the slot's own current key while rejecting keys bound to any other slot in this map.
        /// </summary>
        public VsrgLaneKeyBindPolicy CreatePolicyForLane(int column, bool isAlternate = false)
        {
            ValidateColumn(column);
            return new VsrgLaneKeyBindPolicy(candidate =>
            {
                if (!keyToColumn.TryGetValue(candidate, out byte owner))
                    return false;

                if (owner != column)
                    return true;

                // On the same lane, primary and alternate must still be distinct keys.
                VsrgLaneBinding current = bindings[column];
                return isAlternate ? current.PrimaryKey == candidate : current.AlternateKey == candidate;
            });
        }

        /// <summary>Visual left-to-right logical column indices for this map's <see cref="ScratchSide"/>.</summary>
        public int[] GetVisualColumnOrder() => GetVisualColumnOrder(KeyCount, ScratchMask, ScratchSide);

        /// <summary>
        /// Computes visual left-to-right logical column order for <paramref name="keyCount"/> lanes, placing scratch
        /// lanes (bits set in <paramref name="scratchMask"/>) on the left or right per <paramref name="scratchSide"/>.
        /// A chart for two players, with a scratch as its first and its last lane, keeps one at each edge.
        /// </summary>
        public static int[] GetVisualColumnOrder(int keyCount, ulong scratchMask, ScratchSide scratchSide)
        {
            var keymode = KeymodeKey.Vsrg(keyCount, scratchMask);
            ValidateKeymode(keymode);

            var scratchCols = new List<int>(keyCount);
            var normalCols = new List<int>(keyCount);
            for (int col = 0; col < keyCount; col++)
            {
                if (((scratchMask >> col) & 1UL) != 0UL)
                    scratchCols.Add(col);
                else
                    normalCols.Add(col);
            }

            var order = new int[keyCount];
            int idx = 0;
            if (scratchMask == (1UL | (1UL << (keyCount - 1))))
            {
                for (int col = 0; col < keyCount; col++) order[col] = col;
            }
            else if (scratchSide == ScratchSide.Left)
            {
                foreach (int c in scratchCols) order[idx++] = c;
                foreach (int c in normalCols) order[idx++] = c;
            }
            else
            {
                foreach (int c in normalCols) order[idx++] = c;
                foreach (int c in scratchCols) order[idx++] = c;
            }
            return order;
        }

        // Shift is hard to reach from the home row, so it is the second key where A or ; is free for the first.
        private static VsrgLaneBinding DefaultScratchBinding(int index, int scratchCount, ScratchSide side, Key[] normalKeys)
        {
            VsrgLaneBinding pooled = ScratchPool[index];
            if (index > 1) return pooled;

            bool right = scratchCount == 1 ? side == ScratchSide.Right : index == 1;
            Key beside = right ? Key.Semicolon : Key.A;
            if (Array.IndexOf(normalKeys, beside) >= 0) return pooled;
            return new VsrgLaneBinding(beside, right ? Key.ShiftRight : Key.ShiftLeft);
        }

        private static Key[] GetDefaultNormalKeys(int count) => count switch
        {
            0 => Array.Empty<Key>(),
            1 => new[] { Key.Space },
            2 => new[] { Key.F, Key.J },
            3 => new[] { Key.D, Key.Space, Key.K },
            4 => new[] { Key.D, Key.F, Key.J, Key.K },
            5 => new[] { Key.D, Key.F, Key.Space, Key.J, Key.K },
            6 => new[] { Key.S, Key.D, Key.F, Key.J, Key.K, Key.L },
            7 => new[] { Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L },
            8 => new[] { Key.A, Key.S, Key.D, Key.F, Key.J, Key.K, Key.L, Key.Semicolon },
            9 => new[] { Key.A, Key.S, Key.D, Key.F, Key.Space, Key.J, Key.K, Key.L, Key.Semicolon },
            10 => new[] { Key.A, Key.S, Key.D, Key.F, Key.V, Key.N, Key.J, Key.K, Key.L, Key.Semicolon },
            _ => FallbackNormalPool[..count]
        };

        private static void ValidateKeymode(KeymodeKey keymode)
        {
            if (keymode.Mode != GameMode.Vsrg || !keymode.IsValid)
                throw new ArgumentException($"ERR_VSRG_KEYBIND_KEYMODE: invalid VSRG keymode ({keymode.Mode}, {keymode.KeyCount}K, mask=0x{keymode.ScratchMask:X}).", nameof(keymode));
        }

        private void ValidateColumn(int column)
        {
            if ((uint)column >= (uint)bindings.Length)
                throw new ArgumentOutOfRangeException(nameof(column), column, $"ERR_VSRG_KEYBIND_COLUMN: column must be 0..{bindings.Length - 1}, got {column}.");
        }
    }
}
