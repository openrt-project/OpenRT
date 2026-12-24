using System;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Determines which keys can be bound in a key-binding control and which keys clear an existing binding.
    /// </summary>
    public interface IKeyBindPolicy
    {
        /// <summary>
        /// Returns true when <paramref name="key"/> is permitted for this binding; otherwise returns false and sets
        /// a player-facing <paramref name="refusalReason"/>.
        /// </summary>
        bool IsBindable(Key key, out string? refusalReason);

        /// <summary>Returns true when pressing <paramref name="key"/> clears the current binding instead of binding it.</summary>
        bool IsClearKey(Key key);
    }

    /// <summary>
    /// Key-binding policy for the free typing shortcut; delegates directly to <see cref="FreeTypingKeys"/>.
    /// </summary>
    public sealed class FreeTypingKeyBindPolicy : IKeyBindPolicy
    {
        public static FreeTypingKeyBindPolicy Instance { get; } = new();

        private FreeTypingKeyBindPolicy()
        {
        }

        public bool IsClearKey(Key key) => FreeTypingKeys.IsClearKey(key);

        public bool IsBindable(Key key, out string? refusalReason)
        {
            if (FreeTypingKeys.IsBindable(key))
            {
                refusalReason = null;
                return true;
            }

            refusalReason = FreeTypingKeys.RefusedNote;
            return false;
        }
    }

    /// <summary>
    /// Key-binding policy for VSRG gameplay lanes: permits standard keyboard gameplay keys, refuses system/function
    /// keys, and optionally rejects keys already bound to another lane.
    /// </summary>
    public sealed class VsrgLaneKeyBindPolicy : IKeyBindPolicy
    {
        public static string DisallowedKeyNote => Texts.Settings.LaneKeyRefused();
        public static string DuplicateLaneNote => Texts.Settings.LaneKeyTaken();

        public static VsrgLaneKeyBindPolicy Default { get; } = new();

        private readonly Func<Key, bool>? isDuplicate;

        public VsrgLaneKeyBindPolicy(Func<Key, bool>? isDuplicate = null)
        {
            this.isDuplicate = isDuplicate;
        }

        public bool IsClearKey(Key key) => key is Key.BackSpace or Key.Delete;

        /// <summary>Whether <paramref name="key"/> is in the allowed VSRG gameplay key set.</summary>
        public static bool IsAllowedKey(Key key)
        {
            if (key == Key.Unknown || !Enum.IsDefined(key))
                return false;

            return key is
                (>= Key.A and <= Key.Z) or
                (>= Key.Number0 and <= Key.Number9) or
                (>= Key.Keypad0 and <= Key.Keypad9) or
                Key.KeypadDivide or Key.KeypadMultiply or
                Key.Space or
                Key.ShiftLeft or Key.ShiftRight or
                Key.ControlLeft or Key.ControlRight or
                Key.Semicolon or Key.Comma or Key.Period or Key.Slash or
                Key.BracketLeft or Key.BracketRight or Key.Quote or
                Key.Minus or Key.Plus or Key.BackSlash or Key.NonUSBackSlash or
                Key.Up or Key.Down or Key.Left or Key.Right;
        }

        public bool IsBindable(Key key, out string? refusalReason)
        {
            if (!IsAllowedKey(key))
            {
                refusalReason = DisallowedKeyNote;
                return false;
            }

            if (isDuplicate != null && isDuplicate(key))
            {
                refusalReason = DuplicateLaneNote;
                return false;
            }

            refusalReason = null;
            return true;
        }
    }
}
