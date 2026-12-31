using System;
using System.Collections.Generic;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Input;
using OpenRT.Storage;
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

    /// <summary>Why a play is paused.</summary>
    public enum PauseCause
    {
        /// <summary>The player asked for it, or opened something over the play.</summary>
        Player,

        /// <summary>The play's music can no longer be read, so it cannot go on.</summary>
        MusicLost,

        /// <summary>The device the sound came from has stopped.</summary>
        SoundStopped
    }

    /// <summary>Which part of the pause menu's local offset control was clicked.</summary>
    public enum PauseOffsetControl
    {
        Decrease,
        Reset,
        Increase
    }

    /// <summary>
    /// The pause menu: a card over the dimmed play with three buttons stacked under a title, and the keys that work on it.
    /// It holds which button has the focus (Resume to begin with, the safe answer) and where the pointer is, lays the card out
    /// on the 1920x1080 canvas and draws it. The buttons' places are plain arithmetic, so a click can be placed without a frame
    /// having been drawn.
    /// <para>
    /// A play whose music can no longer be read gets the same card with its cause written where Resume stands, and Play again
    /// to begin with. One whose sound stopped says so above the buttons, and whether Resume brings it back.
    /// </para>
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
        // The card grows upwards by this for a line under its title, so that no button moves.
        private const float CauseHeight = 34f;
        private const float ButtonHeight = 56f;
        private const float ButtonStep = 76f;
        private const float OffsetRowGap = 20f;
        private const float OffsetRowHeight = 44f;
        private const float OffsetButtonWidth = 38f;
        private const float OffsetValueWidth = 96f;
        private const float OffsetControlHeight = 36f;
        private const float OffsetControlGap = 6f;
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
        private static readonly (string Key, Func<string> Label)[] LostHints = { ("Esc", Texts.Pause.LeaveSong), ("Enter", Texts.Common.PickHighlighted) };

        /// <summary>
        /// How long a menu that opened by itself ignores the keys that answer it: the player is still pressing keys for the
        /// song, and Space or Enter among them would answer before anything was read.
        /// </summary>
        public const double KeyDelayMs = 700.0;

        private readonly object sync = new();
        private int focus;
        private Vector2? hover;
        private PauseCause cause;
        private bool noOutput;
        private double keysFromMs = double.NegativeInfinity;
        private bool showLocalOffset;
        private int localOffsetMs;

        /// <summary>Whether the menu stands for a play whose music can no longer be read, which has no Resume.</summary>
        public bool MusicLost => Cause == PauseCause.MusicLost;

        /// <summary>What the menu gives as the reason for the pause.</summary>
        public PauseCause Cause
        {
            get
            {
                lock (sync) return cause;
            }
        }

        /// <summary>Whether nothing takes sound at the moment, so that the play would go on without it.</summary>
        public bool NoOutput
        {
            get
            {
                lock (sync) return noOutput;
            }
        }

        /// <summary>Whether the local beatmap audio offset row is shown (live gameplay on an identified difficulty).</summary>
        public bool ShowLocalOffset
        {
            get
            {
                lock (sync) return showLocalOffset && cause != PauseCause.MusicLost;
            }
        }

        /// <summary>Current local beatmap audio offset in milliseconds shown on the pause menu.</summary>
        public int LocalOffsetMs
        {
            get
            {
                lock (sync) return localOffsetMs;
            }
        }

        /// <summary>Updates the displayed local beatmap audio offset (clamped to <c>[-500, +500]</c> ms).</summary>
        public void SetLocalOffset(int offsetMs)
        {
            lock (sync) localOffsetMs = ChartStateStore.ClampAudioOffset(offsetMs);
        }

        /// <summary>Whether a key pressed at <paramref name="timestampMs"/> may answer the menu (<see cref="KeyDelayMs"/>).</summary>
        public bool AnswersKeysAt(double timestampMs)
        {
            lock (sync) return timestampMs >= keysFromMs;
        }

        /// <summary>
        /// Tells the open menu whether anything takes sound. A pause the player asked for gives the sound as its reason too
        /// from the moment there is none.
        /// </summary>
        public void ShowOutput(bool present)
        {
            lock (sync)
            {
                noOutput = !present;
                if (noOutput && cause == PauseCause.Player) cause = PauseCause.SoundStopped;
            }
        }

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

        /// <summary>Puts the focus on the first button and forgets the pointer, for a menu that opens anew.</summary>
        /// <param name="reason">Why the play is paused.</param>
        /// <param name="nowMs">When the menu opens, on the clock of the key presses.</param>
        /// <param name="showLocalOffset">Whether to display the per-difficulty local offset stepper.</param>
        /// <param name="localOffsetMs">Current local audio offset in milliseconds.</param>
        public void Reset(PauseCause reason = PauseCause.Player, double nowMs = 0.0, bool showLocalOffset = false, int localOffsetMs = 0)
        {
            lock (sync)
            {
                cause = reason;
                noOutput = false;
                keysFromMs = reason == PauseCause.Player ? double.NegativeInfinity : nowMs + KeyDelayMs;
                focus = reason == PauseCause.MusicLost ? 1 : 0;
                hover = null;
                this.showLocalOffset = showLocalOffset && reason != PauseCause.MusicLost;
                this.localOffsetMs = ChartStateStore.ClampAudioOffset(localOffsetMs);
            }
        }

        /// <summary>Moves the focus down (<paramref name="direction"/> above zero) or up one button, wrapping at both ends.</summary>
        public void MoveFocus(int direction)
        {
            lock (sync)
            {
                int first = cause == PauseCause.MusicLost ? 1 : 0;
                focus = first + FocusNavigator.Step(Buttons.Length - first, focus - first, direction);
            }
        }

        /// <summary>Moves the focus to <paramref name="action"/>, as a click on that button does.</summary>
        public void SetFocus(PauseAction action)
        {
            lock (sync)
            {
                if (cause == PauseCause.MusicLost && action == PauseAction.Resume) return;
                focus = Array.FindIndex(Buttons, b => b.Action == action);
            }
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

        /// <summary>The local offset control under <paramref name="canvasPoint"/>, or null when hidden or over none.</summary>
        public PauseOffsetControl? OffsetControlAt(Vector2 canvasPoint)
        {
            if (!ShowLocalOffset) return null;
            var (dec, val, inc) = OffsetControlRects();
            if (dec.Contains(canvasPoint)) return PauseOffsetControl.Decrease;
            if (val.Contains(canvasPoint)) return PauseOffsetControl.Reset;
            if (inc.Contains(canvasPoint)) return PauseOffsetControl.Increase;
            return null;
        }

        /// <summary>Whether <paramref name="canvasPoint"/> lies over the visible local offset row.</summary>
        public bool IsOverOffsetRow(Vector2 canvasPoint) => ShowLocalOffset && OffsetRowRect.Contains(canvasPoint);

        private static float BaseCardHeight =>
            CardPadding + TitleHeight + TitleGap + ButtonStep * (Buttons.Length - 1) + ButtonHeight + HintGap + HintHeight + CardPadding;

        private static float CardTop => (CanvasHeight - BaseCardHeight) / 2f - 20f;

        private static RectangleF CardFor(bool withOffset) => new(
            (CanvasWidth - CardWidth) / 2f,
            CardTop,
            CardWidth,
            BaseCardHeight + (withOffset ? OffsetRowGap + OffsetRowHeight : 0f));

        private static RectangleF Card => CardFor(false);

        private static RectangleF ButtonRect(int index)
        {
            var card = Card;
            return new RectangleF(card.X + CardPadding, card.Y + CardPadding + TitleHeight + TitleGap + index * ButtonStep, card.Width - CardPadding * 2f, ButtonHeight);
        }

        private static RectangleF OffsetRowRect
        {
            get
            {
                var card = Card;
                float y = ButtonRect(Buttons.Length - 1).Bottom + OffsetRowGap;
                return new RectangleF(card.X + CardPadding, y, card.Width - CardPadding * 2f, OffsetRowHeight);
            }
        }

        private static (RectangleF Decrease, RectangleF Value, RectangleF Increase) OffsetControlRects()
        {
            var row = OffsetRowRect;
            float ctrlY = row.Y + (row.Height - OffsetControlHeight) / 2f;
            var inc = new RectangleF(row.Right - OffsetButtonWidth, ctrlY, OffsetButtonWidth, OffsetControlHeight);
            var val = new RectangleF(inc.X - OffsetControlGap - OffsetValueWidth, ctrlY, OffsetValueWidth, OffsetControlHeight);
            var dec = new RectangleF(val.X - OffsetControlGap - OffsetButtonWidth, ctrlY, OffsetButtonWidth, OffsetControlHeight);
            return (dec, val, inc);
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
            PauseCause shown;
            bool silent;
            bool withOffset;
            int offsetMs;
            string focused;
            Vector2? pointer;
            lock (sync)
            {
                shown = cause;
                silent = noOutput;
                withOffset = showLocalOffset && cause != PauseCause.MusicLost;
                offsetMs = localOffsetMs;
                focused = Buttons[focus].Action.ToString();
                pointer = hover;
            }
            bool lost = shown == PauseCause.MusicLost;
            bool soundStopped = shown == PauseCause.SoundStopped;
            var card = CardFor(withOffset);
            if (soundStopped) card = new RectangleF(card.X, card.Y - CauseHeight, card.Width, card.Height + CauseHeight);
            p.Panel(card);

            float y = card.Y + CardPadding;
            string heading = lost ? Texts.Pause.MusicLostHeading()
                : soundStopped && silent ? Texts.Pause.SoundGoneHeading()
                : Texts.Pause.HaltedHeading();
            if (soundStopped)
            {
                p.Text(silent ? Texts.Pause.SoundGoneCause() : Texts.Pause.SoundReturned(),
                    card.X + card.Width / 2f, y + TitleHeight + 8f, 20f, c.Text, align: TextAlign.Centre);
            }
            p.Text(heading, card.X + card.Width / 2f, y, 34f, c.Text, p.Skin.Type.TitleFace, FontWeight.Bold, TextAlign.Centre);
            if (lost)
            {
                var slot = ButtonRect(0);
                p.Text(Texts.Pause.MusicLostCause(), card.X + card.Width / 2f, slot.Y + 16f, 20f, c.Text, align: TextAlign.Centre);
            }

            var targets = new LookTargets();
            for (int i = lost ? 1 : 0; i < Buttons.Length; i++)
            {
                var rect = ButtonRect(i);
                p.Button(rect, silent && Buttons[i].Action == PauseAction.Resume ? Texts.Pause.ContinueSilently() : Buttons[i].Label());
                var target = new FocusTarget(rect, p.Skin.Shape.Radius, p.PanelDepth(true));
                targets.AddFocus(Buttons[i].Action.ToString(), target);
                targets.AddHover(target);
            }

            if (withOffset)
            {
                var row = OffsetRowRect;
                float cy = row.Y + row.Height / 2f;
                p.TextMiddle(Texts.Pause.LocalOffsetLabel(), row.X, cy, 16f, c.Muted, FontFace.Text, FontWeight.Medium);

                var (dec, val, inc) = OffsetControlRects();
                float depth = p.PanelDepth(true);
                float radius = p.Skin.Shape.Radius;
                p.Button(dec, "-");
                p.Panel(val, raised: true);
                var valueColor = offsetMs != 0
                    ? c.AccentOn(p.PanelFace(raised: true).Fill, UiContrastCheck.NormalText)
                    : c.Text;
                p.TextMiddle(
                    ChartStateStore.FormatSignedMilliseconds(offsetMs),
                    val.X + val.Width / 2f,
                    val.Y + val.Height / 2f,
                    16f,
                    valueColor,
                    p.Skin.Type.NumberFace,
                    FontWeight.SemiBold,
                    TextAlign.Centre,
                    tabular: true);
                p.Button(inc, "+");

                targets.AddHover(new FocusTarget(dec, radius, depth));
                targets.AddHover(new FocusTarget(val, radius, depth));
                targets.AddHover(new FocusTarget(inc, radius, depth));
            }

            targets.Paint(p, focused, ringVisible, pointer);

            float lastContentBottom = withOffset ? OffsetRowRect.Bottom : ButtonRect(Buttons.Length - 1).Bottom;
            float hintsY = lastContentBottom + HintGap + HintHeight / 2f;
            var hints = lost ? LostHints : Hints;
            float total = -HintSpacing;
            foreach (var (key, label) in hints) total += p.KeyHintWidth(key, label()) + HintSpacing;
            float x = card.X + (card.Width - total) / 2f;
            foreach (var (key, label) in hints) x += p.KeyHint(x, hintsY, key, label()) + HintSpacing;
        }
    }
}
