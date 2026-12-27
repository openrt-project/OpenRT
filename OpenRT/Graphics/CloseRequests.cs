using System.Runtime.CompilerServices;
using Veldrid.Sdl2;

namespace OpenRT.Graphics
{
    /// <summary>Who asks the game to end.</summary>
    internal enum CloseRequest
    {
        None,
        /// <summary>The player, by the window's close button or the desktop's key for it.</summary>
        Player,
        /// <summary>The system, such as at the end of the session or by SIGTERM.</summary>
        System
    }

    /// <summary>
    /// Finds the requests to end the game among SDL's events, each once. Give it every event in the order SDL hands them out.
    /// </summary>
    internal sealed class CloseRequests
    {
        private bool afterClose;

        // For the last window SDL queues a quit request in the same call as the close request and right behind it
        // (SDL_SendWindowEvent), and every other one on its own. So the event before it is enough to tell them apart.
        public CloseRequest Of(ref SDL_Event e)
        {
            bool closed = afterClose;
            afterClose = e.type == SDL_EventType.WindowEvent
                && Unsafe.As<SDL_Event, SDL_WindowEvent>(ref e).@event == SDL_WindowEventID.Close;
            if (afterClose) return CloseRequest.Player;
            return e.type == SDL_EventType.Quit && !closed ? CloseRequest.System : CloseRequest.None;
        }
    }
}
