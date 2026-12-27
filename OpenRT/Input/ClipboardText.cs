using System;
using System.Runtime.InteropServices;
using Veldrid.Sdl2;

namespace OpenRT.Input
{
    /// <summary>
    /// The clipboard's text for a field. The window system answers its own thread only, so a field asks on the update thread,
    /// the message pump reads on the window's thread, and the field takes what was read at its next step.
    /// </summary>
    public sealed class ClipboardText
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr GetClipboardText();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FreeMemory(IntPtr memory);

        private readonly Func<string?> read;
        private readonly object gate = new();
        private bool asked;
        // Rises with each question and each time one is dropped, so that a read under way knows whether it is still wanted.
        private long question;
        private string? answer;

        /// <param name="read">Reads the clipboard; called by <see cref="Serve"/> only. Null when it holds no text.</param>
        public ClipboardText(Func<string?> read)
        {
            this.read = read ?? throw new ArgumentNullException(nameof(read));
        }

        /// <summary>The clipboard of the system, as SDL gives it.</summary>
        public static ClipboardText OfSystem(Action<string> log) => new(() => ReadSystem(log));

        /// <summary>Asks for the text, in place of an earlier question and its answer.</summary>
        public void Ask()
        {
            lock (gate)
            {
                asked = true;
                question++;
                answer = null;
            }
        }

        /// <summary>Reads what was asked for (the window's thread, after its messages).</summary>
        public void Serve()
        {
            long serving;
            lock (gate)
            {
                if (!asked) return;
                asked = false;
                serving = question;
            }
            // Outside the lock: a slow owner of the clipboard must not hold up the update thread.
            string? text = read();
            lock (gate)
            {
                if (serving == question) answer = text;
            }
        }

        /// <summary>The text that was read since the last look, once; null without one.</summary>
        public string? Take()
        {
            lock (gate)
            {
                string? taken = answer;
                answer = null;
                return taken;
            }
        }

        /// <summary>Drops a question and an answer nobody waits for any more, also one that is being read.</summary>
        public void Forget()
        {
            lock (gate)
            {
                asked = false;
                question++;
                answer = null;
            }
        }

        private static string? ReadSystem(Action<string> log)
        {
            // Sdl2Native.LoadFunction answers null for a function SDL lacks, whatever its documentation says.
            var get = Sdl2Native.LoadFunction<GetClipboardText>("SDL_GetClipboardText");
            var free = Sdl2Native.LoadFunction<FreeMemory>("SDL_free");
            if (get == null || free == null)
            {
                log("[WARN] ERR_CLIPBOARD_UNAVAILABLE: SDL has no function for the clipboard");
                return null;
            }
            IntPtr text = get();
            if (text == IntPtr.Zero) return null;
            try
            {
                return Marshal.PtrToStringUTF8(text) is { Length: > 0 } found ? found : null;
            }
            finally
            {
                free(text);
            }
        }
    }
}
