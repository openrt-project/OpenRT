using System.Collections.Generic;
using System.Numerics;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The keyboard focus and hover of the results screen's controls. The screen itself is drawn by the gallery's code and
    /// reports its buttons and mode segments as (action, rectangle) pairs in Tab order; this holds which one has the focus
    /// (Done to begin with, the button Enter has always pressed) and where the pointer is, and paints the shared ring and
    /// hover wash over them.
    /// </summary>
    public sealed class ResultsControls
    {
        private readonly object sync = new();
        private string focus = PlayResult.DoneAction;
        private Vector2? hover;

        /// <summary>Whether the focus ring is drawn; the game shares one instance between its screens.</summary>
        public FocusVisibility Visibility { get; set; } = new();

        /// <summary>The action of the focused button.</summary>
        public string FocusedAction
        {
            get
            {
                lock (sync) return focus;
            }
        }

        /// <summary>Puts the focus back on Done and forgets the pointer, for a new results screen.</summary>
        public void Reset()
        {
            lock (sync)
            {
                focus = PlayResult.DoneAction;
                hover = null;
            }
        }

        /// <summary>Moves the focus to <paramref name="action"/>, as a click on that button does.</summary>
        public void SetFocus(string action)
        {
            lock (sync) focus = action;
        }

        /// <summary>
        /// Moves the focus to the next (<paramref name="direction"/> above zero) or previous control of <paramref name="actions"/>
        /// in Tab order, wrapping at both ends. Nothing happens without controls.
        /// </summary>
        public void MoveFocus(IReadOnlyList<string> actions, int direction)
        {
            if (actions.Count == 0) return;
            lock (sync) focus = FocusNavigator.Next(actions, focus, direction);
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

        /// <summary>Whether <paramref name="action"/> belongs to the temporary live replay rescore controls.</summary>
        public static bool IsRescoreAction(string action) =>
            action is PlayResult.RescorePreviousAction or PlayResult.RescoreNextAction or PlayResult.RescoreResetAction or PlayResult.RescoreTogglePickerAction
            || PlayResult.IsRescorePickerAction(action);

        /// <summary>Draws the hover wash and the ring over the buttons and mode segments the results screen just drew (draw thread, virtual viewport active).</summary>
        public void Paint(UiPainter p, IReadOnlyList<(string Action, RectangleF Rect)> buttons, string? primaryAction = null)
        {
            string key;
            Vector2? pointer;
            lock (sync)
            {
                key = focus;
                pointer = hover;
            }

            RectangleF? pickerArea = null;
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i].Action == PlayResult.RescorePickerAreaAction)
                {
                    pickerArea = buttons[i].Rect;
                    break;
                }
            }
            bool pointerInsidePicker = pickerArea is { } area && pointer is { } pt && area.Contains(pt);

            var targets = new LookTargets();
            foreach (var (action, rect) in buttons)
            {
                if (action == PlayResult.RescorePickerAreaAction)
                    continue;
                if (pointerInsidePicker && !PlayResult.IsRescorePickerAction(action))
                {
                    // Suppress hover bleed-through onto underlying Results buttons while pointing inside the open picker.
                    bool primary = primaryAction != null
                        ? action == primaryAction
                        : action is PlayResult.RetryAction or PlayResult.PlayAction;
                    targets.AddFocus(action, new FocusTarget(rect, p.Skin.Shape.Radius, p.PanelDepth(primary)));
                    continue;
                }
                if (action is PlayResult.PlayedModeAction or PlayResult.R7ModeAction
                    or PlayResult.RescorePreviousAction or PlayResult.RescoreNextAction or PlayResult.RescoreResetAction or PlayResult.RescoreTogglePickerAction
                    || PlayResult.IsRescorePickerAction(action))
                {
                    FocusTargets.Segment(p, targets, action, rect);
                }
                else
                {
                    bool primary = primaryAction != null
                        ? action == primaryAction
                        : action is PlayResult.RetryAction or PlayResult.PlayAction;
                    FocusTargets.Button(p, targets, action, rect, primary: primary);
                }
            }
            targets.Paint(p, key, Visibility.Visible, pointer);
        }
    }
}
