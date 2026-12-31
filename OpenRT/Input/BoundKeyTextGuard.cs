using System.Collections.Generic;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Keeps the character a key types out of the text when a binding has taken the key: the free typing key (it would type itself
    /// into the box it opens) and the key a settings row binds (it would type itself into the search). The window reports a pump's key
    /// presses and its characters apart, and gives the ones of a pump one timestamp; the characters come in the order of the pump's
    /// text-producing key presses, one for each (see <see cref="TextRepeat.Of"/>). So the guard counts the pump's text-producing presses
    /// up to the taken key, and drops that many characters stamped with the pump, whichever tick routes them. When the window system
    /// delivers the taken key's text event in an adjacent later pump, the guard also drops that matching character within a short
    /// window as long as the later pump did not press an untaken key for it. A character typed after the taken key in the same pump
    /// is kept, and so is one of an earlier pump that happens to be routed in the same tick. While the taken key stays down its
    /// auto-repeated characters are dropped too, until it is released or another key is pressed (only the last key pressed repeats).
    /// Update thread only.
    /// </summary>
    public sealed class BoundKeyTextGuard
    {
        private const double CrossPumpWindowMs = 50.0;

        private readonly List<(Key Key, double StampMs)> pendingDrops = new();
        private readonly List<Key> pumpUnmatchedKeys = new();
        private double pumpStampMs = double.NaN;
        private int pumpPresses;
        private double dropStampMs = double.NaN;
        private int dropped;
        private int toDrop;
        private Key heldKey = Key.Unknown;

        /// <summary>
        /// A key press about to be routed, repeated or not: counted when it types a character. The first press of a key other than the
        /// taken one ends the taken key's repeats.
        /// </summary>
        public void KeyPressed(Key key, ModifierKeys modifiers, double stampMs, bool repeat = false)
        {
            if (!repeat && key != heldKey) heldKey = Key.Unknown;
            if (!TextRepeat.ProducesText(key, modifiers)) return;
            if (stampMs != pumpStampMs)
            {
                pumpStampMs = stampMs;
                pumpPresses = 0;
                pumpUnmatchedKeys.Clear();
            }
            pumpPresses++;
            pumpUnmatchedKeys.Add(key);
        }

        /// <summary>A key came up: the taken key's auto-repeats end with it.</summary>
        public void KeyReleased(Key key)
        {
            if (key == heldKey) heldKey = Key.Unknown;
        }

        /// <summary>
        /// The press of <paramref name="key"/> (already given to <see cref="KeyPressed"/>) was taken by a binding: its character, and
        /// the ones of the pump's text-producing presses before it, are not text, and neither are its repeated characters while it is
        /// held. A key that types nothing takes nothing.
        /// </summary>
        public void Taken(Key key, ModifierKeys modifiers, double stampMs)
        {
            if (!TextRepeat.ProducesText(key, modifiers)) return;
            heldKey = key;
            if (stampMs != dropStampMs)
            {
                dropStampMs = stampMs;
                dropped = 0;
            }
            int presses = stampMs == pumpStampMs ? pumpPresses : 1;
            toDrop = presses - dropped;
            if (stampMs == pumpStampMs) pumpUnmatchedKeys.Clear();
            PruneExpiredPending(stampMs);
            pendingDrops.Add((key, stampMs));
        }

        /// <summary>
        /// Whether an earlier text-producing key press from the same window pump (<paramref name="stampMs"/>) has not
        /// been taken by a binding and will still deliver text after the current key event.
        /// </summary>
        public bool HasPriorPendingText(double stampMs) =>
            pumpStampMs == stampMs && pumpPresses - 1 > (stampMs == dropStampMs ? dropped + toDrop : 0);

        /// <summary>
        /// Whether the character stamped <paramref name="stampMs"/> that is about to be routed is one a binding took; the guard counts it
        /// off. <paramref name="repeat"/> marks a character of a held key's auto-repeat.
        /// </summary>
        public bool TakesCharacter(double stampMs, bool repeat = false)
        {
            if (repeat && heldKey != Key.Unknown)
            {
                if (toDrop > 0 && stampMs == dropStampMs)
                {
                    toDrop--;
                    dropped++;
                }
                TrimPendingAt(stampMs, character: null);
                return true;
            }
            if (toDrop <= 0 || stampMs != dropStampMs) return false;
            toDrop--;
            dropped++;
            TrimPendingAt(stampMs, character: null);
            return true;
        }

        /// <summary>
        /// Whether <paramref name="character"/> stamped <paramref name="stampMs"/> came from a key a binding took, including
        /// a text event delivered in an adjacent later pump.
        /// </summary>
        public bool TakesCharacter(double stampMs, bool repeat, char character)
        {
            if (repeat && heldKey != Key.Unknown)
            {
                if (toDrop > 0 && stampMs == dropStampMs)
                {
                    toDrop--;
                    dropped++;
                }
                TrimPendingAt(stampMs, character);
                return true;
            }

            PruneExpiredPending(stampMs);
            if (!HasPendingAtMatching(stampMs, character)
                && !(stampMs == pumpStampMs && HasUntakenPumpKey(character))
                && TryConsumeCrossPumpPending(stampMs, character))
                return true;

            if (toDrop > 0 && stampMs == dropStampMs)
            {
                toDrop--;
                dropped++;
                TrimPendingAt(stampMs, character);
                return true;
            }

            if (stampMs == pumpStampMs && ConsumeUntakenPumpKey(character)) return false;
            return TryConsumeCrossPumpPending(stampMs, character);
        }

        private bool HasUntakenPumpKey(char character)
        {
            for (int i = 0; i < pumpUnmatchedKeys.Count; i++)
            {
                if (MatchesTakenKey(pumpUnmatchedKeys[i], character)) return true;
            }
            return false;
        }

        private bool HasPendingAtMatching(double stampMs, char character)
        {
            for (int i = 0; i < pendingDrops.Count; i++)
            {
                if (pendingDrops[i].StampMs == stampMs && MatchesTakenKey(pendingDrops[i].Key, character))
                    return true;
            }
            return false;
        }

        private bool TryConsumeCrossPumpPending(double stampMs, char character)
        {
            for (int i = 0; i < pendingDrops.Count; i++)
            {
                var entry = pendingDrops[i];
                if (entry.StampMs < stampMs && stampMs - entry.StampMs <= CrossPumpWindowMs && MatchesTakenKey(entry.Key, character))
                {
                    pendingDrops.RemoveAt(i);
                    if (entry.StampMs == dropStampMs && toDrop > 0)
                    {
                        toDrop--;
                        dropped++;
                    }
                    return true;
                }
            }
            return false;
        }

        private void PruneExpiredPending(double nowMs)
        {
            for (int i = pendingDrops.Count - 1; i >= 0; i--)
            {
                if (nowMs - pendingDrops[i].StampMs > CrossPumpWindowMs)
                    pendingDrops.RemoveAt(i);
            }
        }

        private void TrimPendingAt(double stampMs, char? character)
        {
            if (character is char ch)
            {
                for (int i = 0; i < pendingDrops.Count; i++)
                {
                    if (pendingDrops[i].StampMs == stampMs && MatchesTakenKey(pendingDrops[i].Key, ch))
                    {
                        pendingDrops.RemoveAt(i);
                        return;
                    }
                }
            }

            int atStamp = 0;
            for (int i = 0; i < pendingDrops.Count; i++)
            {
                if (pendingDrops[i].StampMs == stampMs) atStamp++;
            }
            while (atStamp > toDrop)
            {
                int idx = pendingDrops.FindIndex(p => p.StampMs == stampMs);
                if (idx < 0) break;
                pendingDrops.RemoveAt(idx);
                atStamp--;
            }
        }

        private bool ConsumeUntakenPumpKey(char character)
        {
            for (int i = 0; i < pumpUnmatchedKeys.Count; i++)
            {
                if (MatchesTakenKey(pumpUnmatchedKeys[i], character))
                {
                    pumpUnmatchedKeys.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        private static bool MatchesTakenKey(Key key, char character)
        {
            if (key == Key.Minus) return character is '-' or '_';
            if (key == Key.Plus) return character is '=' or '+';
            if (key == Key.KeypadMinus || key == Key.KeypadSubtract) return character == '-';
            if (key == Key.KeypadPlus || key == Key.KeypadAdd) return character == '+';
            if (key == Key.KeypadMultiply) return character == '*';
            if (key == Key.KeypadDivide) return character == '/';
            if (key == Key.KeypadDecimal) return character is '.' or ',';
            if (key is >= Key.Keypad0 and <= Key.Keypad9) return character == (char)('0' + (key - Key.Keypad0));
            if (key == Key.Space) return character == ' ';
            if (key is >= Key.A and <= Key.Z) return char.ToUpperInvariant(character) == (char)('A' + (key - Key.A));
            if (key is >= Key.Number0 and <= Key.Number9)
            {
                int digit = key - Key.Number0;
                return character == (char)('0' + digit) || character == ")!@#$%^&*("[digit];
            }
            return key switch
            {
                Key.Tilde => character is '`' or '~',
                Key.BracketLeft => character is '[' or '{',
                Key.BracketRight => character is ']' or '}',
                Key.Semicolon => character is ';' or ':',
                Key.Quote => character is '\'' or '"',
                Key.Comma => character is ',' or '<',
                Key.Period => character is '.' or '>',
                Key.Slash => character is '/' or '?',
                Key.BackSlash or Key.NonUSBackSlash => character is '\\' or '|',
                _ => false
            };
        }
    }
}
