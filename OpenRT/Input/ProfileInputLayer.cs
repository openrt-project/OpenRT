using System;
using System.Numerics;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// Modal input layer for <see cref="ProfileOverlayScreen"/>. Captures keyboard, text, pointer, and wheel events
    /// while open so screens underneath cannot launch charts or scroll; closes on Esc, Ctrl+P, or clicking outside the sheet.
    /// A press on song select's menu rail goes to the rail.
    /// </summary>
    public sealed class ProfileOverlayInputLayer : InputLayer
    {
        private readonly Func<Vector2, float, float, Vector2> toCanvas;
        private readonly ProfileOverlayScreen screen;
        private readonly IGameInputHost? menuRail;

        public ProfileOverlayInputLayer(IGameInputHost host, ProfileOverlayScreen screen)
            : this((host ?? throw new ArgumentNullException(nameof(host))).ToCanvas, screen)
        {
            menuRail = host;
        }

        public ProfileOverlayInputLayer(Func<Vector2, float, float, Vector2> toCanvas, ProfileOverlayScreen screen)
        {
            this.toCanvas = toCanvas ?? throw new ArgumentNullException(nameof(toCanvas));
            this.screen = screen ?? throw new ArgumentNullException(nameof(screen));
        }

        public override bool IsOpen => screen.IsOpen;

        public override bool IsModal => true;

        public override bool IsClosable => true;

        public override bool LightDismiss => true;

        // The menu rail beside the sheet stays usable: a press on it goes where it points instead of only closing the sheet.
        public override bool Contains(Vector2 point) => screen.PanelContains(ToCanvas(point)) || menuRail?.IsOnMenuRail(point) == true;

        public override void Close() => screen.Close();

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (e.Key == Key.Escape) return false;
            if (InputShortcuts.IsProfileToggle(e))
            {
                if (!e.Repeat) screen.Close();
                return true;
            }
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character) => true;

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            if (!screen.PanelContains(ToCanvas(point)) && menuRail?.PressMenuRail(point) == true) return true;
            screen.PointerDown(ToCanvas(point));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(ToCanvas(point));
            menuRail?.MoveMenuRailPointer(point, timestampMs);
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point));

        public override bool HandleWheel(float notches, Vector2 point)
        {
            screen.Wheel(notches);
            return true;
        }

        private Vector2 ToCanvas(Vector2 point) =>
            toCanvas(point, ProfileOverlayScreen.CanvasWidth, ProfileOverlayScreen.CanvasHeight);
    }
}
