using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>What a button of the pause menu does.</summary>
    public enum PauseAction
    {
        Resume,
        Retry,
        BackToSongSelect
    }

    /// <summary>
    /// The pause menu: a card over the dimmed play with three buttons stacked under a title, and the keys that work on it.
    /// It holds which button has the focus (Resume to begin with, the safe answer) and where the pointer is, lays the card out
    /// on the 1920x1080 canvas and draws it. The buttons' places are plain arithmetic, so a click can be placed without a frame
    /// having been drawn.
    /// <para>
    /// The update thread changes the focus and the pointer and the draw thread paints, so the state is behind a lock.
    /// </para>
    /// </summary>
    public sealed class PauseMenu
    {
        public const float CanvasWidth = 1920f;
        public const float CanvasHeight = 1080f;

        /// <summary>How dark the play under the menu goes.</summary>
        public const float Dimming = 0.6f;

        private const float CardWidth = 460f;
        private const float CardPadding = 44f;
        private const float TitleHeight = 44f;
        private const float TitleGap = 28f;
        private const float ButtonHeight = 56f;
        private const float ButtonStep = 76f;
        private const float HintGap = 36f;
        private const float HintHeight = 26f;
        private const float HintSpacing = 28f;

        // Each button and hint names its text, which is read as it is drawn.
        private static readonly (PauseAction Action, Func<string> Label)[] Buttons =
        {
            (PauseAction.Resume, Texts.Pause.ContinueSong),
            (PauseAction.Retry, Texts.Common.PlayAgain),
            (PauseAction.BackToSongSelect, Texts.Pause.LeaveSong)
        };

        private static readonly (string Key, Func<string> Label)[] Hints = { ("Esc", Texts.Pause.ContinueSong), ("Enter", Texts.Common.PickHighlighted) };

        private readonly object sync = new();
        private int focus;
        private Vector2? hover;

        /// <summary>The buttons from top to bottom.</summary>
        public static IReadOnlyList<PauseAction> Actions { get; } = Array.ConvertAll(Buttons, b => b.Action);

        /// <summary>The button the Enter key presses.</summary>
        public PauseAction FocusedAction
        {
            get
            {
                lock (sync) return Buttons[focus].Action;
            }
        }

        /// <summary>Puts the focus back on Resume and forgets the pointer, for a menu that opens anew.</summary>
        public void Reset()
        {
            lock (sync)
            {
                focus = 0;
                hover = null;
            }
        }

        /// <summary>Moves the focus down (<paramref name="direction"/> above zero) or up one button, wrapping at both ends.</summary>
        public void MoveFocus(int direction)
        {
            lock (sync) focus = FocusNavigator.Step(Buttons.Length, focus, direction);
        }

        /// <summary>Moves the focus to <paramref name="action"/>, as a click on that button does.</summary>
        public void SetFocus(PauseAction action)
        {
            lock (sync) focus = Array.FindIndex(Buttons, b => b.Action == action);
        }

        /// <summary>The pointer moved to <paramref name="canvasPoint"/>; the button under it gets the hover wash.</summary>
        public void PointerMoved(Vector2 canvasPoint)
        {
            lock (sync) hover = canvasPoint;
        }

        /// <summary>Forgets the pointer's position, as when it has left the window.</summary>
        public void ClearHover()
        {
            lock (sync) hover = null;
        }

        /// <summary>The button under <paramref name="canvasPoint"/>, or null when it is over none.</summary>
        public static PauseAction? ActionAt(Vector2 canvasPoint)
        {
            for (int i = 0; i < Buttons.Length; i++)
            {
                if (ButtonRect(i).Contains(canvasPoint)) return Buttons[i].Action;
            }
            return null;
        }

        private static float CardHeight =>
            CardPadding + TitleHeight + TitleGap + ButtonStep * (Buttons.Length - 1) + ButtonHeight + HintGap + HintHeight + CardPadding;

        private static RectangleF Card => new((CanvasWidth - CardWidth) / 2f, (CanvasHeight - CardHeight) / 2f - 20f, CardWidth, CardHeight);

        private static RectangleF ButtonRect(int index)
        {
            var card = Card;
            return new RectangleF(card.X + CardPadding, card.Y + CardPadding + TitleHeight + TitleGap + index * ButtonStep, card.Width - CardPadding * 2f, ButtonHeight);
        }

        /// <summary>Dims the play over the whole window and draws the menu card on it, as <see cref="Paint"/> does.</summary>
        public void PaintOver(UiPainter p, bool ringVisible)
        {
            p.FillScreen(new Colour4(0f, 0f, 0f, Dimming));
            Paint(p, ringVisible);
        }

        /// <summary>
        /// Draws the menu card over whatever is on the canvas, without the dimming (draw thread, virtual viewport active): the
        /// pointer's hover wash first, then the focus ring on the focused button when <paramref name="ringVisible"/>.
        /// </summary>
        public void Paint(UiPainter p, bool ringVisible)
        {
            var c = p.Skin.Colours;
            var card = Card;
            p.Panel(card);

            float y = card.Y + CardPadding;
            p.Text(Texts.Pause.HaltedHeading(), card.X + card.Width / 2f, y, 34f, c.Text, p.Skin.Type.TitleFace, FontWeight.Bold, TextAlign.Centre);

            var targets = new LookTargets();
            for (int i = 0; i < Buttons.Length; i++)
            {
                var rect = ButtonRect(i);
                p.Button(rect, Buttons[i].Label());
                var target = new FocusTarget(rect, p.Skin.Shape.Radius, p.PanelDepth(true));
                targets.AddFocus(Buttons[i].Action.ToString(), target);
                targets.AddHover(target);
            }

            string focused;
            Vector2? pointer;
            lock (sync)
            {
                focused = Buttons[focus].Action.ToString();
                pointer = hover;
            }
            targets.Paint(p, focused, ringVisible, pointer);

            float hintsY = ButtonRect(Buttons.Length - 1).Bottom + HintGap + HintHeight / 2f;
            float total = -HintSpacing;
            foreach (var (key, label) in Hints) total += p.KeyHintWidth(key, label()) + HintSpacing;
            float x = card.X + (card.Width - total) / 2f;
            foreach (var (key, label) in Hints) x += p.KeyHint(x, hintsY, key, label()) + HintSpacing;
        }
    }
}
