using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// Follows the branch commands of a measure chart (<c>#RANDOM</c>, <c>#IF</c>, <c>#SWITCH</c> and their companions)
    /// and says whether the current line belongs to the chart. Every random or switch choice is taken as 1, never
    /// rolled: a chart has to read the same way every time, so that scores compare the same chart.
    /// </summary>
    internal sealed class MeasureBranches
    {
        private enum Kind { Random, If, Switch }

        private enum Case { Seeking, Running, Done }

        private struct Frame
        {
            public Kind Kind;
            public bool Active;
            public bool Matched;
            public Case Case;

            // Whether the lines around the frame were part of the chart when it opened. A frame changes only once those
            // inside it are gone, so this stays true, and only the innermost frame has to be looked at.
            public bool OuterActive;
        }

        private readonly List<Frame> frames = new();

        /// <summary>Whether lines read now are part of the chart.</summary>
        public bool IsActive
        {
            get
            {
                if (frames.Count == 0) return true;
                var frame = frames[^1];
                return frame.OuterActive && frame.Kind switch
                {
                    Kind.If => frame.Active,
                    Kind.Switch => frame.Case == Case.Running,
                    _ => true
                };
            }
        }

        /// <summary>Applies <paramref name="line"/> when it is a branch command, and reports whether it was one.</summary>
        public bool TryConsume(string line)
        {
            int space = line.IndexOfAny(new[] { ' ', '\t' });
            string command = (space < 0 ? line : line[..space]).ToUpperInvariant();
            string argument = space < 0 ? "" : line[(space + 1)..].Trim();
            bool first = int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value == 1;

            switch (command)
            {
                case "#RANDOM":
                case "#SETRANDOM":
                    // #ENDRANDOM is often left out, so a second random at one level replaces the first.
                    if (frames.Count == 0 || frames[^1].Kind != Kind.Random)
                        frames.Add(new Frame { Kind = Kind.Random, OuterActive = IsActive });
                    return true;
                case "#ENDRANDOM":
                    while (frames.Count > 0 && frames[^1].Kind != Kind.Switch)
                    {
                        if (Pop() == Kind.Random) break;
                    }
                    return true;
                case "#IF":
                    // An #IF inside another needs its own #RANDOM, so one that follows an open #IF means its #ENDIF is missing.
                    if (frames.Count > 0 && frames[^1].Kind == Kind.If)
                        Pop();
                    frames.Add(new Frame { Kind = Kind.If, Active = first, Matched = first, OuterActive = IsActive });
                    return true;
                case "#ELSEIF":
                case "#ELSE":
                    if (Innermost(Kind.If) is int branch)
                    {
                        var frame = frames[branch];
                        frame.Active = !frame.Matched && (command == "#ELSE" || first);
                        frame.Matched |= frame.Active;
                        frames[branch] = frame;
                    }
                    return true;
                case "#ENDIF":
                    Close(Kind.If);
                    return true;
                case "#END":
                    if (argument.Equals("IF", StringComparison.OrdinalIgnoreCase))
                        Close(Kind.If);
                    return true;
                case "#SWITCH":
                case "#SETSWITCH":
                    frames.Add(new Frame { Kind = Kind.Switch, Case = Case.Seeking, OuterActive = IsActive });
                    return true;
                case "#CASE":
                    Enter(first);
                    return true;
                case "#DEF":
                    Enter(true);
                    return true;
                case "#SKIP":
                    if (IsActive && Innermost(Kind.Switch) is int running)
                    {
                        var frame = frames[running];
                        frame.Case = Case.Done;
                        frames[running] = frame;
                    }
                    return true;
                case "#ENDSW":
                    Close(Kind.Switch);
                    return true;
                default:
                    return false;
            }
        }

        // A case that already runs falls through into the next one until #SKIP.
        private void Enter(bool matches)
        {
            if (Innermost(Kind.Switch) is not int index) return;
            var frame = frames[index];
            if (matches && frame.Case == Case.Seeking)
                frame.Case = Case.Running;
            frames[index] = frame;
        }

        // The nearest open frame of a kind, after dropping whatever was left open inside it. An #IF is never looked for
        // beyond the switch around the current line.
        private int? Innermost(Kind kind)
        {
            for (int i = frames.Count - 1; i >= 0; i--)
            {
                if (frames[i].Kind == kind)
                {
                    frames.RemoveRange(i + 1, frames.Count - i - 1);
                    return i;
                }
                if (frames[i].Kind == Kind.Switch) break;
            }
            return null;
        }

        private void Close(Kind kind)
        {
            if (Innermost(kind) is not null)
                Pop();
        }

        private Kind Pop()
        {
            Kind kind = frames[^1].Kind;
            frames.RemoveAt(frames.Count - 1);
            return kind;
        }
    }
}
