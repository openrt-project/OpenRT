using System;

namespace OpenRT.Input
{
    /// <summary>
    /// The click of the menus. A menu calls <see cref="Ask"/> where a press opens, closes, chooses or switches something, and
    /// the press that the <see cref="InputStack"/> is handing out clicks at once, a single time however often it is asked. A
    /// press that moves the focus or a selection, steps a value, scrolls, drags a slider, types or finds nothing to do does not
    /// ask. Outside a press there is nothing to click, so what the game does by itself is silent whichever menu it goes through.
    /// </summary>
    public static class MenuClick
    {
        // The click of the press being handed out, until it has sounded. Each thread that routes input has its own.
        [ThreadStatic] private static Action? pending;

        /// <summary>Asks for the click of the press being handled. Best asked before what takes long, such as loading a chart.</summary>
        public static void Ask()
        {
            if (pending is not { } click) return;
            pending = null;
            click();
        }

        /// <summary>Asks for the click when <paramref name="acted"/>, which is returned.</summary>
        public static bool AskIf(bool acted)
        {
            if (acted) Ask();
            return acted;
        }

        internal static void Begin(Action click) => pending = click;

        /// <summary>Ends the press; returns whether it clicked.</summary>
        internal static bool End()
        {
            bool clicked = pending == null;
            pending = null;
            return clicked;
        }
    }
}
