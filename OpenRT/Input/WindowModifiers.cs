using Veldrid;
using Veldrid.Sdl2;

namespace OpenRT.Input
{
    /// <summary>
    /// The modifier keys held right now, read from the window system. The window's input snapshot gives each key event its
    /// modifiers but reports the wheel without any, and tracking Alt from key events would leave it stuck down when the window
    /// loses the focus between the press and the release; the window system's own state is cleared when the focus goes.
    /// </summary>
    public static class WindowModifiers
    {
        /// <summary>The shift, control and alt keys currently held, either side of the keyboard.</summary>
        public static ModifierKeys Current() => Map(Sdl2Native.SDL_GetModState());

        /// <summary>Converts the window system's modifier flags to the ones key events carry.</summary>
        public static ModifierKeys Map(SDL_Keymod state)
        {
            var modifiers = ModifierKeys.None;
            if ((state & (SDL_Keymod.LeftShift | SDL_Keymod.RightShift)) != 0) modifiers |= ModifierKeys.Shift;
            if ((state & (SDL_Keymod.LeftControl | SDL_Keymod.RightControl)) != 0) modifiers |= ModifierKeys.Control;
            if ((state & (SDL_Keymod.LeftAlt | SDL_Keymod.RightAlt)) != 0) modifiers |= ModifierKeys.Alt;
            return modifiers;
        }
    }
}
