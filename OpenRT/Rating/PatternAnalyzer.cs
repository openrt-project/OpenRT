using System;
using System.Collections.Generic;

namespace OpenRT.Rating
{
    /// <summary>
    /// Biomechanical path analyzer: tells ballistic
    /// rolls, which are comfortable typing sequences, from awkward transitions and repetitions.
    /// </summary>
    internal sealed class PatternAnalyzer
    {
        private const int MaxHistory = 16;

        // A hand idle for longer than this no longer counts as active.
        private const double HandActiveWindowMs = 250.0;

        private readonly record struct Press(double Time, int Finger);

        private readonly List<Press> history = new();
        private readonly int[] streakVector = new int[2];
        private readonly int[] streakCount = new int[2];

        /// <summary>
        /// A multiplier for how comfortable the press is after the earlier presses: below 1 for rolls and
        /// alternation, above 1 for repetitions and disjointed transitions. The finger comes from the
        /// player's fingering at this note, so history keeps each note's finger as it was pressed.
        /// </summary>
        public double Analyze(int finger, FingerState fingerState, double time)
        {
            int hand = KeyLayout.HandOf(finger);
            double mod = 1.0;

            int otherHand = hand == 0 ? 1 : 0;
            if (IsHandHolding(otherHand, fingerState, time) && !IsHandActive(otherHand, time))
            {
                mod *= 0.35; // Anchored stability: the other hand holds still.
            }

            int prevFinger = LastFingerOfHand(hand);
            if (prevFinger >= 0)
            {
                int fingerDist = Math.Abs(finger - prevFinger);
                if (fingerDist == 1)
                {
                    // Directional streak: a roll gets easier the longer it continues in one direction.
                    int currentVector = finger - prevFinger;
                    if (currentVector == streakVector[hand])
                    {
                        streakCount[hand]++;
                    }
                    else
                    {
                        streakVector[hand] = currentVector;
                        streakCount[hand] = 1;
                    }

                    mod *= 0.35 * Math.Pow(0.55, Math.Min(streakCount[hand], 6));
                }
                else if (fingerDist == 0)
                {
                    mod *= 1.3; // Repetition (jack).
                    streakCount[hand] = 0;
                }
                else
                {
                    mod *= 1.45; // Disjointed transition.
                    streakCount[hand] = 0;
                }
            }
            else
            {
                mod *= 0.45; // Alternation between hands.
            }

            history.Add(new Press(time, finger));
            if (history.Count > MaxHistory) history.RemoveAt(0);
            return mod;
        }

        private static bool IsHandHolding(int hand, FingerState fingerState, double time)
        {
            int first = KeyLayout.HandFirstFinger(hand);
            for (int i = first; i < first + 5; i++)
            {
                if (fingerState.Get(i).FreeAt > time + 5) return true;
            }
            return false;
        }

        private bool IsHandActive(int hand, double time)
        {
            for (int i = history.Count - 1; i >= 0; i--)
            {
                var press = history[i];
                if (time - press.Time > HandActiveWindowMs) break;
                if (KeyLayout.HandOf(press.Finger) == hand) return true;
            }
            return false;
        }

        private int LastFingerOfHand(int hand)
        {
            for (int i = history.Count - 1; i >= 0; i--)
            {
                if (KeyLayout.HandOf(history[i].Finger) == hand) return history[i].Finger;
            }
            return -1;
        }
    }
}
