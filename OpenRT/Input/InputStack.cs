using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// The one route all UI input takes. Layers are registered bottom to top and an event reaches the open layer on top
    /// first, then the ones under it, until a layer uses it or a modal layer stops it. A fixed <em>root</em> layer sees every
    /// key press and every wheel turn before any of them, so global shortcuts work whatever is open.
    /// <para>
    /// The stack holds no game state and does not know the screens: a layer is a small adapter that answers
    /// <see cref="InputLayer.IsOpen"/> from the state its screen already keeps. It runs on the update thread only; the
    /// registered set may change between events (and from inside a handler) because every event walks a copy of it.
    /// </para>
    /// </summary>
    public sealed class InputStack
    {
        private readonly InputLayer root;
        private readonly FocusVisibility? focusVisibility;
        private readonly Action? menuClick;
        private readonly Func<bool>? playRunning;
        // Whether the left button's press has clicked, so that its release gives no second click.
        private bool pressClicked;
        private InputLayer[] layers = Array.Empty<InputLayer>();

        /// <param name="root">Receives every key press first and every key release first, regardless of the layers.</param>
        /// <param name="focusVisibility">
        /// Told of every key press the root shortcuts leave, and every button press, before the layers see it, so the focus
        /// ring follows the input device in use whichever layer takes the event; null when nothing draws a ring.
        /// </param>
        /// <param name="menuClick">
        /// Plays the menus' click: at most once for each press of a key or a button, when a layer asks for it (see
        /// <see cref="MenuClick"/>) or the press closes a layer. A held key's repeats never click. Null for silent menus.
        /// </param>
        /// <param name="playRunning">
        /// Whether a play runs, unpaused; its presses never click. It is asked before a press is routed, so the press that
        /// resumes a play still does.
        /// </param>
        public InputStack(InputLayer root, FocusVisibility? focusVisibility = null, Action? menuClick = null, Func<bool>? playRunning = null)
        {
            this.root = root ?? throw new ArgumentNullException(nameof(root));
            this.focusVisibility = focusVisibility;
            this.menuClick = menuClick;
            this.playRunning = playRunning;
        }

        // Whether the press that follows may click, which a caller that is told so ends with MenuClick.End.
        private bool BeginPress()
        {
            if (menuClick == null || playRunning?.Invoke() == true) return false;
            MenuClick.Begin(menuClick);
            return true;
        }

        /// <summary>The registered layers from the bottom of the stack to the top.</summary>
        public IReadOnlyList<InputLayer> Layers => layers;

        /// <summary>Puts <paramref name="layer"/> above every layer already registered.</summary>
        public void Push(InputLayer layer)
        {
            ArgumentNullException.ThrowIfNull(layer);
            if (ReferenceEquals(layer, root) || layers.Contains(layer)) throw new InvalidOperationException("ERR_INPUT_LAYER_REGISTERED: the layer is already in the stack");
            layers = layers.Append(layer).ToArray();
        }

        /// <summary>Takes <paramref name="layer"/> out of the stack; false when it was not in it.</summary>
        public bool Remove(InputLayer layer)
        {
            if (!layers.Contains(layer)) return false;
            layers = layers.Where(l => !ReferenceEquals(l, layer)).ToArray();
            return true;
        }

        /// <summary>
        /// A key press. The root sees it first; then each open layer from the top: a layer that does not use Esc is closed
        /// by it when it is closable, and that ends the key. A key they all leave unused, or a modal one stops, is offered
        /// once more through <see cref="InputLayer.HandleUnusedKeyDown"/>. Returns whether anything used the key.
        /// </summary>
        public bool KeyDown(in TimestampedKeyEvent e)
        {
            if (e.Repeat || !BeginPress()) return RouteKeyDown(e);
            try
            {
                return RouteKeyDown(e);
            }
            finally
            {
                MenuClick.End();
            }
        }

        private bool RouteKeyDown(in TimestampedKeyEvent e)
        {
            if (root.HandleKeyDown(e)) return true;
            focusVisibility?.NoteKey(e.Key, e.Modifiers);
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (!layer.IsOpen) continue;
                if (layer.HandleKeyDown(e)) return true;
                if (e.Key == Key.Escape && layer.IsClosable)
                {
                    MenuClick.Ask();
                    layer.Close();
                    return true;
                }
                if (layer.IsModal) break;
            }
            return Unused(snapshot, e);
        }

        // A press no screen had a use for, offered once more to every open layer, over a modal one or under it.
        private static bool Unused(InputLayer[] snapshot, in TimestampedKeyEvent e)
        {
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                if (snapshot[i].IsOpen && snapshot[i].HandleUnusedKeyDown(e)) return true;
            }
            return false;
        }

        /// <summary>
        /// A key release. Every open layer receives it, whether or not a layer above used it and whether or not one is
        /// modal: a key pressed in a layer must be released in that layer even when an overlay opened in between, or the
        /// key would stay held. Returns whether any layer used the release.
        /// </summary>
        public bool KeyUp(in TimestampedKeyEvent e)
        {
            bool used = root.HandleKeyUp(e);
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (layer.IsOpen && layer.HandleKeyUp(e)) used = true;
            }
            return used;
        }

        /// <summary>A typed character, to the open layers from the top until one uses it or a modal one is reached.</summary>
        public bool Text(char character)
        {
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (!layer.IsOpen) continue;
                if (layer.HandleText(character)) return true;
                if (layer.IsModal) return false;
            }
            return false;
        }

        /// <summary>
        /// A left button press at <paramref name="point"/>. A light-dismiss layer the press lands outside of is closed
        /// and the press ends there; otherwise the press goes down the open layers like any other event.
        /// </summary>
        public bool PointerDown(Vector2 point, double timestampMs = 0.0, ModifierKeys modifiers = ModifierKeys.None)
        {
            pressClicked = false;
            if (!BeginPress()) return RoutePointerDown(point, timestampMs, modifiers);
            try
            {
                return RoutePointerDown(point, timestampMs, modifiers);
            }
            finally
            {
                pressClicked = MenuClick.End();
            }
        }

        private bool RoutePointerDown(Vector2 point, double timestampMs, ModifierKeys modifiers)
        {
            focusVisibility?.NotePointerPress();
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (!layer.IsOpen) continue;
                if (layer.LightDismiss && !layer.Contains(point))
                {
                    MenuClick.Ask();
                    layer.Close();
                    return true;
                }
                if (layer.HandlePointerDown(point, timestampMs, modifiers)) return true;
                if (layer.IsModal) return false;
            }
            return false;
        }

        /// <summary>
        /// A right button press at <paramref name="point"/>, to the open layers from the top until one uses it or a modal one is
        /// reached. It never light-dismisses a layer: only the left button does.
        /// </summary>
        public bool SecondaryPointerDown(Vector2 point, double timestampMs = 0.0)
        {
            if (!BeginPress()) return RouteSecondaryPointerDown(point, timestampMs);
            try
            {
                return RouteSecondaryPointerDown(point, timestampMs);
            }
            finally
            {
                MenuClick.End();
            }
        }

        private bool RouteSecondaryPointerDown(Vector2 point, double timestampMs)
        {
            focusVisibility?.NotePointerPress();
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (!layer.IsOpen) continue;
                if (layer.HandleSecondaryPointerDown(point, timestampMs)) return true;
                if (layer.IsModal) return false;
            }
            return false;
        }

        /// <summary>A pointer movement, to the open layers from the top until one uses it or a modal one is reached.</summary>
        public bool PointerMove(Vector2 point, double timestampMs = 0.0)
        {
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (!layer.IsOpen) continue;
                if (layer.HandlePointerMove(point, timestampMs)) return true;
                if (layer.IsModal) return false;
            }
            return false;
        }

        /// <summary>
        /// A left button release. Every open layer receives it, whichever one took the press, so a drag always ends. A press that
        /// could have become a drag acts only here, and clicks here.
        /// </summary>
        public void PointerUp(Vector2 point, double timestampMs = 0.0)
        {
            bool clicked = pressClicked;
            pressClicked = false;
            if (clicked || !BeginPress())
            {
                RoutePointerUp(point, timestampMs);
                return;
            }
            try
            {
                RoutePointerUp(point, timestampMs);
            }
            finally
            {
                MenuClick.End();
            }
        }

        private void RoutePointerUp(Vector2 point, double timestampMs)
        {
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                if (snapshot[i].IsOpen) snapshot[i].HandlePointerUp(point, timestampMs);
            }
        }

        /// <summary>
        /// A wheel turn with the pointer at <paramref name="point"/>. The root sees it first, with the modifier keys held and the
        /// time of the turn; then it goes to the topmost open layer whose panel contains the point, or to a modal layer
        /// wherever the point is, and a layer that does not use it passes it down unless it is modal.
        /// </summary>
        public bool Wheel(float notches, Vector2 point, ModifierKeys modifiers = ModifierKeys.None, double timestampMs = 0.0)
        {
            if (root.HandleRootWheel(notches, point, modifiers, timestampMs)) return true;
            var snapshot = layers;
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                var layer = snapshot[i];
                if (!layer.IsOpen) continue;
                if (!layer.IsModal && !layer.Contains(point)) continue;
                if (layer.HandleWheel(notches, point, modifiers)) return true;
                if (layer.IsModal) return false;
            }
            return false;
        }
    }
}
