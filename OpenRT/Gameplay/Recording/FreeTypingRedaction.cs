using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Recording
{
    /// <summary>
    /// Takes what was typed in the free typing box out of a RhythmTyper replay, so that no saved file carries it: the
    /// characters, the Backspaces, and the keys pressed while the box was open together with their releases. The box's
    /// openings and closings stay.
    /// </summary>
    /// <remarks>
    /// Nothing removed plays a part in judging: a press made while the box is open hits no note and takes up no hold, and a
    /// character or a Backspace counts only when a typing section takes it. The replay is therefore judged the same with
    /// and without them, by every ruleset. When the box is open follows from the toggles, the typing sections and the speed
    /// (a section that starts closes it), which is why the chart's sections are needed.
    /// </remarks>
    public static class FreeTypingRedaction
    {
        /// <summary>Whether <paramref name="replay"/> can hold text of the box: only a replay in which it opened can.</summary>
        public static bool MayHoldText(OrtrReplay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);
            return !replay.IsVsrgRuleset && replay.Typing.Any(input => input.Kind == OrtrTypingKind.FreeToggle);
        }

        /// <summary>
        /// Removes the box's content from <paramref name="replay"/>, moving the event ranges of its pauses with it.
        /// <paramref name="sections"/> are the typing sections of the chart that was played. Returns whether anything was
        /// removed; the replay is left as it is otherwise.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The replay's speed is not positive.</exception>
        /// <exception cref="OverflowException">The replay's speed, offset or times do not fit the tick arithmetic.</exception>
        public static bool Remove(OrtrReplay replay, IReadOnlyList<TickJudgeTypingSection> sections)
        {
            ArgumentNullException.ThrowIfNull(sections);
            if (!MayHoldText(replay)) return false;

            int ratePermille = checked((int)replay.RatePermille);
            long pressOffset = InputTiming.PressOffsetTicks(checked((int)replay.AudioOffsetMs), ratePermille);
            // The box's state does not depend on notes or windows, so a judge without them follows it.
            var judge = new TickJudge(Array.Empty<TickJudgeNote>(), sections, default, ratePermille);

            var typing = replay.Typing;
            var events = replay.Events;
            var keptTyping = new List<OrtrTypingInput>(typing.Count);
            var keptEvents = new List<OrtrEvent>(events.Count);
            // How many events are kept ahead of each index, for the pause ranges.
            var keptAhead = new int[events.Count + 1];
            var down = new bool[byte.MaxValue + 1];
            var pressedInBox = new bool[byte.MaxValue + 1];

            int ti = 0;
            int ki = 0;
            while (ti < typing.Count || ki < events.Count)
            {
                // The order re-judging reads them in: a typing input goes first on equal ticks.
                if (ti < typing.Count && (ki >= events.Count || typing[ti].TimeTicks <= events[ki].TimeTicks))
                {
                    OrtrTypingInput input = typing[ti++];
                    long at = InputTiming.JudgedPressTicks(input.TimeTicks, pressOffset);
                    bool kept = true;
                    switch (input.Kind)
                    {
                        case OrtrTypingKind.Char:
                            kept = judge.ProcessTypingChar(at, input.CharScalar).HandledBySection || !judge.FreeTypingOpen;
                            break;
                        case OrtrTypingKind.Backspace:
                            kept = judge.ProcessTypingBackspace(at).HandledBySection || !judge.FreeTypingOpen;
                            break;
                        default:
                            judge.ProcessFreeTypingToggle(at);
                            break;
                    }
                    if (kept) keptTyping.Add(input);
                }
                else
                {
                    keptAhead[ki] = keptEvents.Count;
                    OrtrEvent keyEvent = events[ki++];
                    judge.AdvanceTo(InputTiming.JudgedPressTicks(keyEvent.TimeTicks, pressOffset));
                    byte key = keyEvent.Key;
                    bool kept;
                    if (keyEvent.Kind == OrtrEventKind.Press)
                    {
                        if (!down[key]) pressedInBox[key] = judge.FreeTypingOpen;
                        // A second press of a held key does nothing, so one made in the box can go too.
                        kept = !pressedInBox[key] && (!down[key] || !judge.FreeTypingOpen);
                        down[key] = true;
                    }
                    else
                    {
                        // A key held since before the box opened is released in the replay: its release can judge a hold.
                        kept = down[key] ? !pressedInBox[key] : !judge.FreeTypingOpen;
                        down[key] = false;
                        pressedInBox[key] = false;
                    }
                    if (kept) keptEvents.Add(keyEvent);
                }
            }
            keptAhead[events.Count] = keptEvents.Count;

            if (keptTyping.Count == typing.Count && keptEvents.Count == events.Count) return false;

            replay.Typing = keptTyping;
            replay.Events = keptEvents;
            replay.Pauses = replay.Pauses
                .Select(pause => pause with
                {
                    StartEventIndex = keptAhead[Math.Clamp(pause.StartEventIndex, 0, events.Count)],
                    EndEventIndex = keptAhead[Math.Clamp(pause.EndEventIndex, 0, events.Count)]
                })
                .ToList();
            return true;
        }
    }
}
