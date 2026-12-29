using System;
using System.Numerics;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// The modal layer of the <see cref="MusicScreen"/>, which covers song select: it takes every key, character, click and
    /// wheel turn while open. Esc clears the search, then closes; Ctrl+M closes.
    /// </summary>
    public sealed class MusicInputLayer : InputLayer
    {
        private readonly IGameInputHost host;
        private readonly MusicScreen screen;

        public MusicInputLayer(IGameInputHost host, MusicScreen screen)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.screen = screen ?? throw new ArgumentNullException(nameof(screen));
        }

        public override bool IsOpen => screen.IsOpen;

        public override bool IsModal => true;

        public override bool IsClosable => true;

        public override bool Contains(Vector2 point) => true;

        public override void Close() => screen.Close();

        public override bool HandleKeyDown(in TimestampedKeyEvent e)
        {
            if (InputShortcuts.IsMusicToggle(e))
            {
                if (!e.Repeat) screen.Close();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsProfileToggle(e))
            {
                if (!e.Repeat) host.ToggleProfile();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsSettingsToggle(e))
            {
                screen.Close();
                host.OpenSettingsSidebar();
                MenuClick.Ask();
                return true;
            }
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            return screen.HandleKey(e.Key, e.Modifiers);
        }

        public override bool HandleText(char character)
        {
            screen.HandleText(character);
            return true;
        }

        public override bool HandlePointerDown(Vector2 point, double timestampMs)
        {
            screen.PointerDown(ToCanvas(point));
            return true;
        }

        public override bool HandlePointerMove(Vector2 point, double timestampMs)
        {
            screen.PointerMoved(ToCanvas(point));
            return true;
        }

        public override void HandlePointerUp(Vector2 point, double timestampMs) => screen.PointerUp(ToCanvas(point));

        public override bool HandleWheel(float notches, Vector2 point)
        {
            screen.Wheel(notches, ToCanvas(point));
            return true;
        }

        private Vector2 ToCanvas(Vector2 point) => host.ToCanvas(point, MusicView.Width, MusicView.Height);
    }
}
