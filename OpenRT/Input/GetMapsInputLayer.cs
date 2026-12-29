using System;
using System.Numerics;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Input
{
    /// <summary>
    /// The modal layer of the <see cref="GetMapsScreen"/>, which covers song select: it takes every key, character, click and
    /// wheel turn while open. Esc lets go of what is chosen or searched, then closes.
    /// </summary>
    public sealed class GetMapsInputLayer : InputLayer
    {
        private readonly IGameInputHost host;
        private readonly GetMapsScreen screen;

        public GetMapsInputLayer(IGameInputHost host, GetMapsScreen screen)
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
            // Windows reports AltGr, which types letters such as ó, as Control and Alt together: in a field that is no shortcut.
            if (screen.TypesInACardField && e.Modifiers.HasFlag(ModifierKeys.Control) && e.Modifiers.HasFlag(ModifierKeys.Alt)) return true;
            if (InputShortcuts.IsMusicToggle(e))
            {
                MenuClick.Ask();
                if (!e.Repeat) host.OpenMusic();
                return true;
            }
            if (InputShortcuts.IsProfileToggle(e))
            {
                MenuClick.Ask();
                if (!e.Repeat) host.ToggleProfile();
                return true;
            }
            if (InputShortcuts.IsSettingsToggle(e))
            {
                MenuClick.Ask();
                screen.Close();
                host.OpenSettingsSidebar();
                return true;
            }
            if (InputShortcuts.IsRepeatedActivation(e)) return true;
            // Held down, Delete would cancel one download after the other, and Ctrl+J would go to and fro.
            if (e.Repeat && !screen.TypesInACardField && (e.Key == Key.Delete
                || (e.Key == Key.J && e.Modifiers.HasFlag(ModifierKeys.Control) && !e.Modifiers.HasFlag(ModifierKeys.Alt)))) return true;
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

        private Vector2 ToCanvas(Vector2 point) => host.ToCanvas(point, GetMapsView.Width, GetMapsView.Height);
    }
}
