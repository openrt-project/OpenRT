using System;

namespace OpenRT.Audio
{
    /// <summary>The four volumes the control shows, in the order it lists them from the top.</summary>
    public enum VolumeMeter
    {
        Master,
        Music,
        Hitsounds,
        Buttons
    }

    /// <summary>The levels a <see cref="VolumeControlState"/> reads and changes; the game backs it with the audio settings.</summary>
    public interface IVolumeLevels
    {
        /// <summary>The meter's level as a whole slider position from 0 to 100.</summary>
        int Get(VolumeMeter meter);

        /// <summary>Sets the meter's level to a whole slider position from 0 to 100.</summary>
        void Set(VolumeMeter meter, int percent);

        /// <summary>Whether all audio is silenced; the levels keep their values while it is.</summary>
        bool Muted { get; set; }
    }

    /// <summary>The control as one frame draws it: opacity from 0 to 1, the selected meter and the four levels as whole percents.</summary>
    public sealed record VolumeControlSnapshot(float Opacity, VolumeMeter Selected, bool Muted, int Master, int Music, int Hitsounds, int Buttons)
    {
        public int LevelOf(VolumeMeter meter) => meter switch
        {
            VolumeMeter.Master => Master,
            VolumeMeter.Music => Music,
            VolumeMeter.Hitsounds => Hitsounds,
            _ => Buttons
        };
    }

    /// <summary>
    /// The global volume control without any drawing or input source: whether it is shown, which meter is selected, how
    /// fast a held key or a spinning wheel changes it, and when it hides again. Every call carries the time as whole
    /// milliseconds on one clock, so the machine is deterministic and needs no timer of its own; the owner calls
    /// <see cref="Update"/> once per frame so the hide timer can run.
    /// <para>
    /// The first notch or press while the control is hidden only shows it, so a stray wheel turn never changes a volume
    /// unseen. Later ones change the selected meter by 1, 2, 3 and then 5 percent as they follow each other closely, and
    /// by 1 again after a pause. The control hides one second after the last activity, and never while the pointer is over it.
    /// </para>
    /// <para>All members run on the update thread; the draw thread reads <see cref="Snapshot"/>.</para>
    /// </summary>
    public sealed class VolumeControlState
    {
        /// <summary>How long the control takes to fade in and to fade out.</summary>
        public const int FadeMs = 100;

        /// <summary>How long after the last change, hover or press the control hides.</summary>
        public const int HideDelayMs = 1000;

        /// <summary>A change this soon after the previous one takes the next larger step; a pause of this length starts over at 1.</summary>
        public const int StepWindowMs = 150;

        private static readonly int[] StepSizes = { 1, 2, 3, 5 };
        private static readonly int MeterCount = Enum.GetValues<VolumeMeter>().Length;

        private readonly IVolumeLevels levels;
        private long shownAtMs;
        // Far enough back that a control never shown has no fade out left, and far enough from the minimum that nowMs - hiddenAtMs cannot overflow.
        private long hiddenAtMs = long.MinValue / 2;
        private long lastActivityMs;
        private long lastStepMs;
        private bool hasStepped;
        private int streak;

        public VolumeControlState(IVolumeLevels levels)
        {
            this.levels = levels ?? throw new ArgumentNullException(nameof(levels));
        }

        /// <summary>Whether the control is shown and takes input; false from the moment it starts to fade out.</summary>
        public bool Visible { get; private set; }

        /// <summary>The meter the wheel and the Alt+Up / Alt+Down keys change; the master volume whenever the control opens.</summary>
        public VolumeMeter Selected { get; private set; } = VolumeMeter.Master;

        /// <summary>Whether the pointer is over the card, which keeps it shown.</summary>
        public bool PointerOverCard { get; private set; }

        /// <summary>Whether all audio is silenced.</summary>
        public bool Muted => levels.Muted;

        public int LevelOf(VolumeMeter meter) => levels.Get(meter);

        /// <summary>The card's opacity from 0 to 1 at <paramref name="nowMs"/>, rising while it fades in and falling while it fades out.</summary>
        public float Opacity(long nowMs)
        {
            if (Visible) return Math.Clamp((nowMs - shownAtMs) / (float)FadeMs, 0f, 1f);
            return Math.Clamp(1f - (nowMs - hiddenAtMs) / (float)FadeMs, 0f, 1f);
        }

        /// <summary>Whether anything of the card is on screen at <paramref name="nowMs"/>, which includes the fade out.</summary>
        public bool IsDrawn(long nowMs) => Visible || nowMs - hiddenAtMs < FadeMs;

        /// <summary>
        /// What the draw thread needs of the control at <paramref name="nowMs"/>, or null when nothing of it is on screen. The
        /// machine itself belongs to the update thread; the draw thread is handed this copy.
        /// </summary>
        public VolumeControlSnapshot? Snapshot(long nowMs) => IsDrawn(nowMs)
            ? new VolumeControlSnapshot(Opacity(nowMs), Selected, Muted, levels.Get(VolumeMeter.Master), levels.Get(VolumeMeter.Music), levels.Get(VolumeMeter.Hitsounds), levels.Get(VolumeMeter.Buttons))
            : null;

        /// <summary>Starts the hide when the time has come; call once per frame.</summary>
        public void Update(long nowMs)
        {
            if (!Visible || PointerOverCard || nowMs - lastActivityMs < HideDelayMs) return;
            Hide(nowMs);
        }

        /// <summary>
        /// One notch or press toward more (<paramref name="direction"/> above 0) or less (below 0) volume. While the control
        /// is hidden it only shows it: nothing changes and the press does not count toward the step size.
        /// </summary>
        public void Step(int direction, long nowMs)
        {
            if (direction == 0) return;
            if (!Visible)
            {
                Show(nowMs);
                return;
            }

            lastActivityMs = nowMs;
            streak = hasStepped && nowMs - lastStepMs < StepWindowMs ? Math.Min(streak + 1, StepSizes.Length - 1) : 0;
            hasStepped = true;
            lastStepMs = nowMs;

            int current = levels.Get(Selected);
            int next = Math.Clamp(current + Math.Sign(direction) * StepSizes[streak], 0, 100);
            if (next != current) levels.Set(Selected, next);
        }

        /// <summary>
        /// Selects the previous (below 0) or next (above 0) meter, stopping at the first and the last. Only a shown control
        /// takes it; false when hidden, so the key stays free for whatever else uses it.
        /// </summary>
        public bool Select(int direction, long nowMs)
        {
            if (!Visible) return false;
            lastActivityMs = nowMs;
            Selected = (VolumeMeter)Math.Clamp((int)Selected + Math.Sign(direction), 0, MeterCount - 1);
            return true;
        }

        /// <summary>
        /// The pointer moved. Over a meter it selects that meter; over the card between meters it keeps the selection; away from the
        /// card the hide timer runs from now. Ignored while the control is hidden.
        /// </summary>
        public void PointerMoved(bool overCard, VolumeMeter? overMeter, long nowMs)
        {
            if (!Visible) return;
            if (overCard || PointerOverCard) lastActivityMs = nowMs;
            PointerOverCard = overCard;
            if (overCard && overMeter is { } meter) Selected = meter;
        }

        /// <summary>A press on the card keeps it shown.</summary>
        public void Pressed(long nowMs)
        {
            if (Visible) lastActivityMs = nowMs;
        }

        /// <summary>Silences all audio, or restores it; the levels are not touched.</summary>
        public void ToggleMute(long nowMs)
        {
            if (Visible) lastActivityMs = nowMs;
            levels.Muted = !levels.Muted;
        }

        private void Show(long nowMs)
        {
            // A control shown again in the middle of its fade out rises from where it was instead of jumping to nothing.
            float startOpacity = Opacity(nowMs);
            Visible = true;
            shownAtMs = nowMs - (long)(startOpacity * FadeMs);
            lastActivityMs = nowMs;
            Selected = VolumeMeter.Master;
            PointerOverCard = false;
        }

        private void Hide(long nowMs)
        {
            Visible = false;
            hiddenAtMs = nowMs;
        }
    }
}
