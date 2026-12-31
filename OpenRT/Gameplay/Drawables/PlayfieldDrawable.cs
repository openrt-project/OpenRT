using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;
using OpenRT.Storyboards;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Drawables
{
    public class ActiveJudgmentPopup
    {
        public Vector2 Position { get; set; }
        public HitResult Result { get; set; }
        public double SpawnTime { get; set; }
    }

    public class HitParticle
    {
        public Vector2 Position { get; set; }
        public Vector2 Velocity { get; set; }
        public Colour4 Color { get; set; }
        public double SpawnTime { get; set; }
        public double LifetimeMs { get; set; } = 500.0;
        public float Size { get; set; } = 6f;
    }

    public class PlayfieldDrawable : CompositeDrawable
    {
        public VirtualKeyboardDrawable Keyboard { get; }
        public URBarDrawable URBar { get; }
        public ScoreHUDDrawable ScoreHUD { get; }

        /// <summary>The loaded chart's typing sections as they are played: characters typed go here while one is open.</summary>
        public TypingPlay Typing { get; }

        private readonly SkinManager skinManager;
        private readonly ISamplePlayer audioManager;
        private readonly ScoreProcessor scoreProcessor;
        private readonly ComboBreakSound comboBreakSound = new();
        private BeatmapDifficulty? currentDifficulty;

        /// <summary>
        /// The loaded chart's own hit sounds, set after <see cref="LoadDifficulty"/>; null when every note sounds as the game's
        /// hit sound.
        /// </summary>
        public HitSoundPlay? HitSounds { get; set; }

        private readonly List<ActiveJudgmentPopup> activePopups = new();
        private readonly List<HitParticle> activeParticles = new();
        private readonly object popupLock = new();
        private readonly Random random = new();
        private readonly Colour4[] judgmentColours = new Colour4[6];
        private readonly string?[] judgmentHexes = new string?[6];

        // The judgment shown at the top of the playfield. The judging thread replaces the whole record and the draw thread
        // reads one snapshot of it, so the pair of fields never tears.
        private sealed record TopJudgment(HitResult Result, double SpawnTime);
        private volatile TopJudgment? topJudgment;
        private readonly NoteJudgmentLog noteJudgments = new();

        public double CurrentTrackTime { get; set; } = 0;

        // Set by Flush and cleared by the next Update, whose caller writes the new play's CurrentTrackTime just before it, or
        // by ShowAt; Draw reads this flag before the time and shows no chart while it is set.
        private volatile bool clockPending;

        /// <summary>Whether the playfield shows no chart yet because the clock still holds the previous play's time (see <see cref="Flush"/>).</summary>
        public bool IsClockPending => clockPending;

        /// <summary>The chart time drawing runs on: the clock less the audio and visual offsets. Typing boxes are drawn on it.</summary>
        public double RenderTimeMs => CurrentTrackTime - RenderOffsetMs;

        /// <summary>Chart milliseconds subtracted from the clock for the automatic miss check (the audio offset).</summary>
        public double JudgementOffsetMs { get; set; }

        /// <summary>
        /// Chart milliseconds by which a release's judged time runs behind a press's (the release offset at the playback rate).
        /// Rhythm Judge alone needs it between releases: it moves when a hold that is never released runs out.
        /// </summary>
        public double ReleaseOffsetMs { get; set; }

        /// <summary>Chart milliseconds subtracted from the clock when drawing (the audio plus visual offset).</summary>
        public double RenderOffsetMs { get; set; }

        /// <summary>
        /// The clock's playback rate. Approach and fade durations are set at normal speed and stretch with the rate in chart
        /// time, as in Rhythm Typer, so they last as long in real time at any speed.
        /// </summary>
        public double PlaybackRate
        {
            get => playbackRate;
            set
            {
                playbackRate = value;
                Typing.PlaybackRate = value;
            }
        }

        private double playbackRate = 1.0;

        /// <summary>
        /// Optional Hidden-mod override applied during replay playback; when non-null, replaces
        /// <see cref="SkinManager.HiddenApproach"/> without mutating the player's setting.
        /// </summary>
        public bool? ReplayHiddenOverride { get; set; }

        // One chart's note colours, rebuilt on the draw thread when the chart, a colouring setting or the skin changes.
        private sealed record ChartColouring(BeatmapDifficulty Difficulty, IReadOnlyList<SnapTimingPoint> Points, NoteColouring Colouring);
        private volatile ChartColouring? chartColouring;
        private volatile bool colouringChanged;
        private readonly Dictionary<HitNote, int> noteIndex = new();

        // Keys currently down. A press of a key already down is an auto-repeat and must not judge a note.
        private readonly HashSet<string> heldKeys = new(StringComparer.OrdinalIgnoreCase);
        private readonly object heldKeysLock = new();

        // Pausing keeps a hold whose key stays down; one let go during the pause is suspended inside tickJudge until
        // pressed again within the miss window or expired. Touched on the update thread only.
        private bool holdsPaused;
        private long holdsPausedAtTicks;
        private bool replayDriven;
        private double? drainDisplayTimeMs;
        private TickJudge tickJudge;
        private bool[] syncedNoteSettled = Array.Empty<bool>();
        private int externalSyncCursor;
        private readonly Dictionary<string, byte> fallbackKeys = new(StringComparer.OrdinalIgnoreCase);
        private byte nextFallbackKey = FormatKeys.KeyCount;
        private readonly object storyboardLogLock = new();
        private volatile StoryboardInputLog? storyboardInputLog;

        /// <summary>
        /// Live storyboard input log that receives judged <c>press</c>, <c>release</c>, <c>hit</c>, and <c>miss</c>
        /// events during gameplay, or <see langword="null"/> when no storyboard is active.
        /// </summary>
        public StoryboardInputLog? StoryboardInputLog
        {
            get => storyboardInputLog;
            set => storyboardInputLog = value;
        }

        /// <summary>Evaluates <paramref name="storyboardRenderer"/> at <paramref name="songTimeTicks"/> synchronized against live log appends.</summary>
        public void EvaluateStoryboard(StoryboardRenderer storyboardRenderer, long songTimeTicks)
        {
            ArgumentNullException.ThrowIfNull(storyboardRenderer);
            lock (storyboardLogLock)
            {
                storyboardRenderer.Evaluate(songTimeTicks);
            }
        }

        /// <summary>Clears live events from the attached <see cref="StoryboardInputLog"/> for a retry.</summary>
        public void ClearStoryboardInputLog()
        {
            var log = storyboardInputLog;
            if (log == null) return;
            lock (storyboardLogLock)
            {
                log.Clear();
            }
        }

        public PlayfieldDrawable(SkinManager skinManager, ISamplePlayer audioManager, ScoreProcessor scoreProcessor)
        {
            this.skinManager = skinManager;
            this.audioManager = audioManager;
            this.scoreProcessor = scoreProcessor;
            Typing = new TypingPlay(scoreProcessor, audioManager);
            tickJudge = CreateTickJudge(Array.Empty<TickJudgeNote>(), Array.Empty<TickJudgeTypingSection>());
            Typing.AttachJudge(tickJudge, Array.Empty<TypingSection>(), Array.Empty<TickJudgePreparedTypingSection>(), PrepareTickJudgeForStep);

            scoreProcessor.Listen(GameMode.Typing, HandleJudgment);

            skinManager.SnapColoringEnabled.ValueChanged += _ => colouringChanged = true;
            skinManager.SnapMode.ValueChanged += _ => colouringChanged = true;
            skinManager.HoldSnapColoring.ValueChanged += _ => colouringChanged = true;
            skinManager.SnapColours.ValueChanged += _ => colouringChanged = true;
            skinManager.SimultaneousNotes.ValueChanged += _ => colouringChanged = true;
            skinManager.IgnoreSimultaneousHolds.ValueChanged += _ => colouringChanged = true;
            skinManager.SimultaneousNoteColour.ValueChanged += _ => colouringChanged = true;
            skinManager.CurrentSkin.ValueChanged += _ => colouringChanged = true;

            Keyboard = new VirtualKeyboardDrawable(skinManager)
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                Position = new Vector2(0, -60)
            };

            URBar = new URBarDrawable(scoreProcessor, skinManager)
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                Position = new Vector2(0, -18)
            };

            ScoreHUD = new ScoreHUDDrawable(scoreProcessor, skinManager);

            Add(Keyboard);
            Add(URBar);
            Add(ScoreHUD);
        }

        private void HandleJudgment(JudgmentEvent evt)
        {
            // The rule sees every judgment, including the ones this handler ignores below, to know the combo each miss ends.
            bool breakSounds = comboBreakSound.Judged(evt.Result, scoreProcessor.Combo);
            // A typing judgment makes no hitsound and no combo break sound, and shows with its box, not as an indicator.
            if (evt.IsTyping || string.IsNullOrEmpty(evt.Key) || evt.Result == HitResult.None) return;

            var skin = skinManager.CurrentSkin.Value;

            // 1. Trigger hitsounds. A release is judged under Rhythm Judge but is no hit: it shows its judgment without sound,
            // glow or particles.
            bool hit = evt.Result != HitResult.Miss && !evt.IsRelease;
            if (hit)
            {
                if (evt.Note is HitNote hn && hn.Type == NoteType.Typing)
                    audioManager.PlaySample("typesound");
                else if (HitSounds is { } sounds && evt.Note is HitNote struck && noteIndex.TryGetValue(struck, out int index))
                    sounds.Hit(index);
                else
                    audioManager.PlaySample("hitsound");
            }
            else if (breakSounds)
            {
                audioManager.PlaySample("combobreak");
            }
            // A release has no sound of its own, but a chart's hit sounds can give the end of a hold one.
            if (evt.IsRelease && evt.Note is HitNote released && noteIndex.TryGetValue(released, out int ended))
                SettleHoldSound(ended, lost: evt.Result == HitResult.Miss);

            Vector2 center = Keyboard.GetKeyCenter(evt.Key);

            // 2. Hit glow on the key, in the glow colour of the note's colouring
            if (hit && evt.Note is HitNote glowNote && glowNote.Type != NoteType.Typing)
            {
                var colouring = ColouringOf(glowNote, out int glowIndex);
                Colour4 glowColour = NoteColours.HitGlow(
                    skin.Colors,
                    glowNote.Key,
                    glowNote.Type == NoteType.Hold,
                    colouring?.Simultaneous(glowIndex),
                    colouring?.Snap(glowIndex));
                // The game times the glow in chart time against the unscaled note fade-out setting.
                Keyboard.ShowHitGlow(evt.Key, glowColour, skinManager.NoteFadeOutMs.Value);
            }

            // 3. Hit explosion particles, in the note's ring colour as Rhythm Typer tints them
            if (hit && skinManager.ParticlesEnabled.Value)
            {
                Colour4 particleColor = skin.Colors.Accent;
                if (evt.Note is HitNote hn && ColouringOf(hn, out int index) is { } c)
                {
                    particleColor = hn.Type == NoteType.Hold
                        ? NoteColours.HoldRing(skin.Colors, hn.Key, c.Simultaneous(index), c.Snap(index))
                        : NoteColours.TapRing(skin.Colors, hn.Key, c.Simultaneous(index), c.Snap(index));
                }

                lock (popupLock)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        double angle = random.NextDouble() * Math.PI * 2.0;
                        float speed = (float)(random.NextDouble() * 220.0 + 80.0);
                        activeParticles.Add(new HitParticle
                        {
                            Position = center,
                            Velocity = new Vector2((float)Math.Cos(angle) * speed, (float)Math.Sin(angle) * speed - 60f),
                            Color = particleColor,
                            SpawnTime = evt.Time,
                            LifetimeMs = 450.0 + random.NextDouble() * 200.0,
                            Size = (float)(random.NextDouble() * 4.0 + 4.0)
                        });
                    }

                    if (activeParticles.Count > 100)
                    {
                        activeParticles.RemoveRange(0, activeParticles.Count - 100);
                    }
                }
            }

            // "Show marvelous" off hides the best judgment's word, and "Hide perfect judgments" hides the two best.
            bool officialRt = scoreProcessor.ActiveOfficialRtMode;
            bool hidden = (officialRt && evt.Result == HitResult.Marvelous)
                || JudgmentIndicator.IsHiddenBySettings(evt.Result, skinManager.ShowMarvelousJudgments.Value, skinManager.HidePerfectJudgments.Value);

            if (skinManager.JudgmentPosition.Value == JudgmentPosition.TopOfPlayfield)
            {
                // A hidden judgment still takes the indicator's place, so the one before it does not linger as if it were current,
                // and still replaces a typing popup, which shares the place.
                noteJudgments.Record(evt.Time);
                topJudgment = hidden ? null : new TopJudgment(evt.Result, evt.Time);
                return;
            }

            if (hidden) return;

            lock (popupLock)
            {
                activePopups.Add(new ActiveJudgmentPopup
                {
                    Position = center,
                    Result = evt.Result,
                    SpawnTime = evt.Time
                });

                if (activePopups.Count > 30)
                    activePopups.RemoveAt(0);
            }
        }

        /// <summary>A key press at <paramref name="time"/> (chart milliseconds, offsets already applied).</summary>
        public void HandleKeyDown(string keyStr, double time)
        {
            if (string.IsNullOrEmpty(keyStr)) return;
            lock (heldKeysLock)
            {
                if (!heldKeys.Add(keyStr)) return;
            }

            Keyboard.PressKey(keyStr);

            PrepareTickJudgeForStep();
            byte keyNum = ResolveKeyNumber(keyStr, registerIfMissing: true);
            long judgedTicks = InputTiming.MillisecondsToTicks(time);
            if (keyNum < FormatKeys.KeyCount && storyboardInputLog is { } sbLog)
            {
                lock (storyboardLogLock) sbLog.RecordPress(judgedTicks, keyNum);
            }
            var outcome = tickJudge.ProcessPress(judgedTicks, keyNum);

            switch (outcome.Status)
            {
                case TickJudgePressStatus.ResumedHold:
                    if (currentDifficulty != null && (uint)outcome.NoteIndex < (uint)currentDifficulty.Notes.Count)
                    {
                        currentDifficulty.Notes[outcome.NoteIndex].Holding = true;
                        HitSounds?.Resume(outcome.NoteIndex);
                    }
                    break;
                case TickJudgePressStatus.NoTarget:
                    if (currentDifficulty != null)
                        audioManager.PlaySample("typesound", 0.6f);
                    break;
            }
        }

        /// <summary>
        /// The free typing key at <paramref name="time"/> (chart milliseconds, offsets already applied): opens or closes the unscored
        /// box (see <see cref="TypingPlay.ToggleFree"/>). Returns whether the box changed.
        /// </summary>
        public bool ToggleFreeTyping(double time) => Typing.ToggleFree(TypingTime(time));

        /// <summary>
        /// A character the keyboard layout produced at <paramref name="time"/> (chart milliseconds, offsets already applied);
        /// only an open typing section or the free typing box takes it.
        /// </summary>
        public void HandleText(char character, double time) => Typing.Type(character, TypingTime(time));

        /// <summary>Backspace or Delete at <paramref name="time"/> (chart milliseconds, offsets already applied); the open typing section or free typing box takes it.</summary>
        public void HandleBackspace(double time) => Typing.Backspace(TypingTime(time));

        // Typing sections are judged on the clock notes are judged on (the audio offset) and drawn on the render clock, as notes are.
        private static double TypingTime(double judgedTime) => judgedTime;

        /// <summary>A key release when press and release judged times coincide.</summary>
        public void HandleKeyUp(string keyStr, double time) => HandleKeyUp(keyStr, time, time);

        /// <summary>
        /// A key release with separate press-clock expiration time (<paramref name="judgedTime"/>) and
        /// release-clock hold-release time (<paramref name="releaseTime"/>), both in chart milliseconds.
        /// </summary>
        public void HandleKeyUp(string keyStr, double judgedTime, double releaseTime)
        {
            if (string.IsNullOrEmpty(keyStr)) return;
            bool wasHeld;
            lock (heldKeysLock)
            {
                wasHeld = heldKeys.Remove(keyStr);
            }
            Keyboard.ReleaseKey(keyStr);

            PrepareTickJudgeForStep();
            byte keyNum = ResolveKeyNumber(keyStr, registerIfMissing: false);
            long judgedTicks = InputTiming.MillisecondsToTicks(judgedTime);
            long releaseTicks = InputTiming.MillisecondsToTicks(releaseTime);
            if (wasHeld && keyNum < FormatKeys.KeyCount && storyboardInputLog is { } sbLog)
            {
                lock (storyboardLogLock) sbLog.RecordRelease(releaseTicks, keyNum);
            }
            var outcomes = tickJudge.ProcessRelease(judgedTicks, releaseTicks, keyNum, holdsPaused, holdsPausedAtTicks);
            if (currentDifficulty == null) return;

            for (int i = 0; i < outcomes.Count; i++)
            {
                var outcome = outcomes[i];
                if ((uint)outcome.NoteIndex >= (uint)currentDifficulty.Notes.Count) continue;
                var note = currentDifficulty.Notes[outcome.NoteIndex];
                note.Holding = false;
                SettleHoldSound(outcome.NoteIndex, lost: outcome.Suspended || outcome.ReleasedWithMiss || outcome.Broken);
                if (!outcome.Suspended && !outcome.ReleasedWithMiss && !outcome.Broken)
                {
                    // The draw thread reads the release time first, so the miss flag is written before it.
                    note.ReleasedWithMiss = false;
                    note.ReleaseTimeMs = InputTiming.TicksToMilliseconds(outcome.ReleaseTicks);
                }
            }
        }

        /// <summary>
        /// Releases every held key when the window loses focus and press/release judged times coincide.
        /// </summary>
        public void ReleaseAllKeys(double time) => ReleaseAllKeys(time, time);

        /// <summary>
        /// Releases every held key on focus loss using separate press-clock expiration time
        /// (<paramref name="judgedTime"/>) and release-clock time (<paramref name="releaseTime"/>).
        /// </summary>
        public void ReleaseAllKeys(double judgedTime, double releaseTime)
        {
            string[] keys;
            lock (heldKeysLock)
            {
                keys = new string[heldKeys.Count];
                heldKeys.CopyTo(keys);
            }
            // A replay stores these releases by ascending key number (ReplayRecorder.RecordReleaseAll). Under Rhythm Judge the
            // order can decide the combo, as when one hold breaks and another is judged, so the live play takes the same.
            Array.Sort(keys, (a, b) => ResolveKeyNumber(a, registerIfMissing: false).CompareTo(ResolveKeyNumber(b, registerIfMissing: false)));
            foreach (var key in keys)
            {
                HandleKeyUp(key, judgedTime, releaseTime);
            }
        }

        /// <summary>
        /// Ends the sounds of a hold that was let go: its loop stops, and its end is heard unless it was
        /// <paramref name="lost"/>. A hold is heard once, however often it is told.
        /// </summary>
        public void SettleHoldSound(int noteIndex, bool lost)
        {
            if (lost) HitSounds?.Lose(noteIndex);
            else HitSounds?.Complete(noteIndex);
        }

        /// <summary>As <see cref="SettleHoldSound(int, bool)"/> for a hold that was kept to its end, by its note.</summary>
        public void SettleHoldSound(HitNote note)
        {
            if (noteIndex.TryGetValue(note, out int index)) SettleHoldSound(index, lost: false);
        }

        /// <summary>
        /// The play pauses at <paramref name="pausedAtMs"/> (chart milliseconds, offsets applied). A hold whose key stays down
        /// through the pause carries on. A hold whose key comes up during it is judged later: pressing the key again within
        /// the miss window after the resume carries it on, as a press within the miss window hits a note; otherwise it counts
        /// as let go at the pause. A pause neither costs a hold nor shortens one, and pausing again does not move that window.
        /// </summary>
        public void PauseHolds(double pausedAtMs)
        {
            holdsPaused = true;
            holdsPausedAtTicks = InputTiming.MillisecondsToTicks(pausedAtMs);
        }

        /// <summary>The play resumes: a hold let go from now on is judged at its own release again.</summary>
        public void ResumeHolds() => holdsPaused = false;

        /// <summary>
        /// Replays a key press at exact judged <paramref name="judgedTicks"/> without millisecond rounding.
        /// Duplicate presses of an already-held key still advance <see cref="TickJudge"/> to <paramref name="judgedTicks"/>
        /// first so expiration order matches <see cref="TickJudge.ProcessPress"/>.
        /// </summary>
        public void HandleReplayPress(string keyName, long judgedTicks)
        {
            if (string.IsNullOrEmpty(keyName)) return;
            replayDriven = true;
            if (FormatKeys.TryFromPlayfield(keyName, out byte canonicalKey))
                keyName = FormatKeys.ToPlayfieldKey(canonicalKey);

            PrepareTickJudgeForStep();

            bool added;
            lock (heldKeysLock)
            {
                added = heldKeys.Add(keyName);
            }

            if (!added)
            {
                tickJudge.AdvanceTo(judgedTicks);
                return;
            }

            Keyboard.PressKey(keyName);

            byte keyNum = ResolveKeyNumber(keyName, registerIfMissing: true);
            if (keyNum < FormatKeys.KeyCount && storyboardInputLog is { } sbLog)
            {
                lock (storyboardLogLock) sbLog.RecordPress(judgedTicks, keyNum);
            }

            var outcome = tickJudge.ProcessPress(judgedTicks, keyNum);
            switch (outcome.Status)
            {
                case TickJudgePressStatus.ResumedHold:
                    if (currentDifficulty != null && (uint)outcome.NoteIndex < (uint)currentDifficulty.Notes.Count)
                    {
                        currentDifficulty.Notes[outcome.NoteIndex].Holding = true;
                        HitSounds?.Resume(outcome.NoteIndex);
                    }
                    break;
                case TickJudgePressStatus.NoTarget:
                    if (currentDifficulty != null)
                        audioManager.PlaySample("typesound", 0.6f);
                    break;
            }
        }

        /// <summary>Replays a key release when press-clock expiration ticks and release-clock judged ticks coincide.</summary>
        public void HandleReplayRelease(string keyName, long releaseTicks, bool isPaused, long pausedAtJudgedTicks) =>
            HandleReplayRelease(keyName, releaseTicks, releaseTicks, isPaused, pausedAtJudgedTicks);

        /// <summary>
        /// Replays a key release with exact press-clock expiration tick (<paramref name="judgedPressTicks"/>) and
        /// release-clock hold-evaluation tick (<paramref name="releaseTicks"/>).
        /// </summary>
        public void HandleReplayRelease(
            string keyName,
            long judgedPressTicks,
            long releaseTicks,
            bool isPaused,
            long pausedAtJudgedTicks)
        {
            if (string.IsNullOrEmpty(keyName)) return;
            replayDriven = true;
            if (FormatKeys.TryFromPlayfield(keyName, out byte canonicalKey))
                keyName = FormatKeys.ToPlayfieldKey(canonicalKey);

            bool wasHeld;
            lock (heldKeysLock)
            {
                wasHeld = heldKeys.Remove(keyName);
            }
            Keyboard.ReleaseKey(keyName);

            PrepareTickJudgeForStep();
            byte keyNum = ResolveKeyNumber(keyName, registerIfMissing: false);
            if (wasHeld && keyNum < FormatKeys.KeyCount && storyboardInputLog is { } sbLog)
            {
                lock (storyboardLogLock) sbLog.RecordRelease(releaseTicks, keyNum);
            }

            var outcomes = tickJudge.ProcessRelease(judgedPressTicks, releaseTicks, keyNum, isPaused, pausedAtJudgedTicks);
            if (currentDifficulty == null) return;

            for (int i = 0; i < outcomes.Count; i++)
            {
                var outcome = outcomes[i];
                if ((uint)outcome.NoteIndex >= (uint)currentDifficulty.Notes.Count) continue;
                var note = currentDifficulty.Notes[outcome.NoteIndex];
                note.Holding = false;
                SettleHoldSound(outcome.NoteIndex, lost: outcome.Suspended || outcome.ReleasedWithMiss || outcome.Broken);
                if (!outcome.Suspended && !outcome.ReleasedWithMiss && !outcome.Broken)
                {
                    // The draw thread reads the release time first, so the miss flag is written before it.
                    note.ReleasedWithMiss = false;
                    note.ReleaseTimeMs = InputTiming.TicksToMilliseconds(outcome.ReleaseTicks);
                }
            }
        }

        /// <summary>Replays one typing input (<c>char</c>, <c>backspace</c>, or <c>freeToggle</c>) at exact judged <paramref name="ticks"/>.</summary>
        public void HandleReplayTyping(OrtrTypingKind kind, int charScalar, long ticks)
        {
            replayDriven = true;
            switch (kind)
            {
                case OrtrTypingKind.Char:
                    Typing.ReplayType(charScalar, ticks);
                    break;
                case OrtrTypingKind.Backspace:
                    Typing.ReplayBackspace(ticks);
                    break;
                case OrtrTypingKind.FreeToggle:
                    Typing.ReplayToggleFreeTyping(ticks);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(kind),
                        kind,
                        $"ERR_PLAYFIELD_REPLAY_TYPING_KIND_INVALID: unknown typing kind {kind}.");
            }
        }

        internal void AdvanceReplayTicks(long judgedTicks)
        {
            replayDriven = true;
            PrepareTickJudgeForStep();
            tickJudge.AdvanceTo(judgedTicks);
        }

        internal void DrainReplayRemaining()
        {
            replayDriven = true;
            if (currentDifficulty == null) return;
            PrepareTickJudgeForStep();
            tickJudge.DrainRemaining();
        }

        private int EffectiveRatePermille =>
            scoreProcessor.HasReplayOverride ? scoreProcessor.RatePermille : InputTiming.RateToPermille(playbackRate);

        private long ReleaseOffsetTicks => InputTiming.MillisecondsToTicks(ReleaseOffsetMs);

        private TickJudge CreateTickJudge(IReadOnlyList<TickJudgeNote> notes, IReadOnlyList<TickJudgeTypingSection> typingSections) =>
            new(
                notes,
                typingSections,
                scoreProcessor.TickWindows,
                EffectiveRatePermille,
                HandleTickJudgeJudgment,
                HandleSuspendedHoldSettled,
                Typing.HandleFreeTypingClosed)
            {
                ReleaseWindows = scoreProcessor.ReplayReleaseWindowsOverride,
                RhythmJudge = scoreProcessor.RhythmJudgeTickRules,
                OfficialRtMode = scoreProcessor.ActiveOfficialRtMode,
                ReleaseOffsetTicks = ReleaseOffsetTicks
            };

        private void PrepareTickJudgeForStep()
        {
            tickJudge.Windows = scoreProcessor.TickWindows;
            tickJudge.ReleaseWindows = scoreProcessor.ReplayReleaseWindowsOverride;
            tickJudge.RatePermille = EffectiveRatePermille;
            tickJudge.RhythmJudge = scoreProcessor.RhythmJudgeTickRules;
            tickJudge.OfficialRtMode = scoreProcessor.ActiveOfficialRtMode;
            tickJudge.ReleaseOffsetTicks = ReleaseOffsetTicks;
            if (currentDifficulty == null) return;

            var notes = currentDifficulty.Notes;
            int count = Math.Min(notes.Count, syncedNoteSettled.Length);
            while (externalSyncCursor < count && syncedNoteSettled[externalSyncCursor]) externalSyncCursor++;
            for (int i = externalSyncCursor; i < count; i++)
            {
                if (!syncedNoteSettled[i] && (notes[i].Hit || notes[i].Missed))
                {
                    syncedNoteSettled[i] = true;
                    tickJudge.MarkNoteExternallySettled(i);
                }
            }
        }

        private byte ResolveKeyNumber(string keyStr, bool registerIfMissing)
        {
            if (FormatKeys.TryFromPlayfield(keyStr, out byte keyNum)) return keyNum;
            if (fallbackKeys.TryGetValue(keyStr, out byte existing)) return existing;
            if (registerIfMissing && nextFallbackKey < byte.MaxValue)
            {
                byte assigned = nextFallbackKey++;
                fallbackKeys[keyStr] = assigned;
                return assigned;
            }
            return byte.MaxValue;
        }

        private void HandleTickJudgeJudgment(TickJudgeJudgment judgment)
        {
            if (judgment.Kind is TickJudgeJudgmentKind.TypingComplete or TickJudgeJudgmentKind.TypingTimeout)
            {
                Typing.HandleJudgeJudgment(judgment, drainDisplayTimeMs ?? Typing.FinishDisplayTimeOverrideMs);
                return;
            }

            if (currentDifficulty == null || (uint)judgment.TargetIndex >= (uint)currentDifficulty.Notes.Count)
                return;

            var note = currentDifficulty.Notes[judgment.TargetIndex];
            double offsetMs = InputTiming.TicksToMilliseconds(judgment.ErrorTicks);
            double timeMs = InputTiming.TicksToMilliseconds(judgment.JudgedAtTicks);

            switch (judgment.Kind)
            {
                case TickJudgeJudgmentKind.NoteHit:
                    if (judgment.TargetIndex < syncedNoteSettled.Length) syncedNoteSettled[judgment.TargetIndex] = true;
                    note.Hit = true;
                    note.HitTimeMs = timeMs;
                    if (note.Type == NoteType.Hold) note.Holding = true;
                    RecordStoryboardNoteJudgment(judgment.JudgedAtTicks, note, isHit: true, judgment.Result);
                    scoreProcessor.ApplyJudgment(judgment.Result, offsetMs, timeMs, note.Key, note, judgment.ErrorTicks, points: judgment.Points);
                    break;
                case TickJudgeJudgmentKind.HoldRelease:
                    note.Holding = false;
                    bool missed = judgment.Result == HitResult.Miss;
                    // The draw thread reads the release time first, so the miss flag is written before it.
                    note.ReleasedWithMiss = missed;
                    note.ReleaseTimeMs = timeMs;
                    if (missed) RecordStoryboardNoteJudgment(judgment.JudgedAtTicks, note, isHit: false, HitResult.Miss);
                    scoreProcessor.ApplyJudgment(
                        judgment.Result,
                        offsetMs,
                        drainDisplayTimeMs ?? timeMs,
                        note.Key,
                        note,
                        judgment.ErrorTicks,
                        isRelease: true,
                        points: judgment.Points);
                    break;
                case TickJudgeJudgmentKind.HoldBreak:
                    // The hold is not over: it keeps no release time, and may be taken up again.
                    note.Holding = false;
                    HitSounds?.Lose(judgment.TargetIndex);
                    if (!judgment.EndsCombo) break;
                    scoreProcessor.BreakCombo();
                    if (comboBreakSound.Judged(HitResult.Miss, scoreProcessor.Combo))
                        audioManager.PlaySample("combobreak");
                    break;
                case TickJudgeJudgmentKind.NoteMiss:
                    if (judgment.TargetIndex < syncedNoteSettled.Length) syncedNoteSettled[judgment.TargetIndex] = true;
                    note.Missed = true;
                    RecordStoryboardNoteJudgment(judgment.JudgedAtTicks, note, isHit: false, HitResult.Miss);
                    scoreProcessor.ApplyJudgment(HitResult.Miss, offsetMs, drainDisplayTimeMs ?? timeMs, note.Key, note, judgment.ErrorTicks, points: judgment.Points);
                    break;
                case TickJudgeJudgmentKind.HoldEarlyRelease:
                    note.Holding = false;
                    // The draw thread reads the release time first, so the miss flag is written before it.
                    note.ReleasedWithMiss = true;
                    note.ReleaseTimeMs = timeMs;
                    RecordStoryboardNoteJudgment(judgment.JudgedAtTicks, note, isHit: false, HitResult.Miss);
                    scoreProcessor.ApplyJudgment(HitResult.Miss, offsetMs, timeMs, note.Key, note, judgment.ErrorTicks, isRelease: true);
                    break;
                case TickJudgeJudgmentKind.SuspendedHoldMiss:
                    RecordStoryboardNoteJudgment(judgment.JudgedAtTicks, note, isHit: false, HitResult.Miss);
                    scoreProcessor.ApplyJudgment(HitResult.Miss, offsetMs, timeMs, note.Key, note, judgment.ErrorTicks);
                    break;
            }
        }

        private void RecordStoryboardNoteJudgment(long judgedTicks, HitNote note, bool isHit, HitResult result)
        {
            var sbLog = storyboardInputLog;
            if (sbLog == null || !FormatKeys.TryFromPlayfield(note.Key, out byte keyNum))
                return;

            OrtmNoteKind noteKind = note.Type switch
            {
                NoteType.Hold => OrtmNoteKind.Hold,
                NoteType.Catch => OrtmNoteKind.Catch,
                NoteType.Typing => OrtmNoteKind.Typing,
                _ => OrtmNoteKind.Tap
            };
            byte judgmentId = result switch
            {
                HitResult.Marvelous => 0,
                HitResult.Perfect => 1,
                HitResult.Great => 2,
                HitResult.Good => 3,
                HitResult.Bad => 4,
                _ => 5
            };

            lock (storyboardLogLock)
            {
                if (isHit) sbLog.RecordHit(judgedTicks, keyNum, noteKind, judgmentId);
                else sbLog.RecordMiss(judgedTicks, keyNum, noteKind, judgmentId);
            }
        }

        private void HandleSuspendedHoldSettled(TickJudgeReleaseOutcome outcome)
        {
            if (currentDifficulty == null || (uint)outcome.NoteIndex >= (uint)currentDifficulty.Notes.Count)
                return;

            var note = currentDifficulty.Notes[outcome.NoteIndex];
            // The draw thread reads the release time first, so the miss flag is written before it.
            note.ReleasedWithMiss = outcome.ReleasedWithMiss;
            note.ReleaseTimeMs = InputTiming.TicksToMilliseconds(outcome.ReleaseTicks);
        }

        /// <summary>The number of judgment popups on screen now.</summary>
        public int PopupCount
        {
            get
            {
                lock (popupLock) return activePopups.Count;
            }
        }

        /// <summary>The judgment the top-of-playfield indicator shows now, or null when it shows none.</summary>
        public HitResult? TopJudgmentResult => topJudgment?.Result;

        /// <summary>
        /// The newest note judgment made for the top indicator, whatever its text shows, that has reached <paramref name="renderTimeMs"/>
        /// on the render clock, or <see cref="JudgmentStream.None"/>. A typing popup older than it is replaced.
        /// </summary>
        public double LatestNoteJudgmentAtOrBefore(double renderTimeMs) => noteJudgments.LatestAtOrBefore(renderTimeMs);

        /// <summary>
        /// Whether the top indicator shows at <paramref name="renderTimeMs"/> on the render clock: it has a judgment inside its
        /// lifetime that no typing judgment made at the same moment or later has replaced (<see cref="JudgmentStream"/>).
        /// </summary>
        public bool TopJudgmentShowsAt(double renderTimeMs)
        {
            var shown = topJudgment;
            if (shown == null) return false;
            double elapsed = JudgmentIndicator.ElapsedRealMs(renderTimeMs, shown.SpawnTime, PlaybackRate);
            return JudgmentIndicator.IsVisible(elapsed)
                && !JudgmentStream.TypingReplacesNote(Typing.LatestJudgmentAtOrBefore(renderTimeMs), shown.SpawnTime);
        }

        /// <summary>The number of hit particles on screen now.</summary>
        public int ParticleCount
        {
            get
            {
                lock (popupLock) return activeParticles.Count;
            }
        }

        /// <summary>
        /// Ends the current play: every effect, held key, pressed key, glow, error tick, note judgement and score of it is
        /// dropped, so the next play (of this chart or another) starts from a playfield nothing has touched. Settings, the
        /// skin and the loaded chart stay. Call it on the update thread when leaving a play and before loading a chart.
        /// </summary>
        public void Flush()
        {
            lock (heldKeysLock)
            {
                heldKeys.Clear();
            }
            holdsPaused = false;
            holdsPausedAtTicks = 0;
            replayDriven = false;
            externalSyncCursor = 0;
            Array.Clear(syncedNoteSettled);
            tickJudge.Reset();
            lock (popupLock)
            {
                activePopups.Clear();
                activeParticles.Clear();
            }
            topJudgment = null;
            noteJudgments.Clear();
            Typing.Reset();

            URBar.Clear();
            Keyboard.ResetKeys();
            if (currentDifficulty != null)
            {
                foreach (var note in currentDifficulty.Notes) note.ResetPlayState();
            }
            scoreProcessor.Reset();
            comboBreakSound.Reset();
            HitSounds?.Reset();
            ClearStoryboardInputLog();

            // CurrentTrackTime still holds the previous play's clock until the next update; a frame drawn before it would
            // show that moment of the new chart.
            clockPending = true;
        }

        /// <summary>Makes <paramref name="difficulty"/> the chart on the playfield, starting from a flushed state (<see cref="Flush"/>).</summary>
        public void LoadDifficulty(BeatmapDifficulty difficulty)
        {
            Flush();
            HitSounds = null;
            currentDifficulty = difficulty;

            fallbackKeys.Clear();
            nextFallbackKey = FormatKeys.KeyCount;
            syncedNoteSettled = new bool[difficulty.Notes.Count];
            externalSyncCursor = 0;

            noteIndex.Clear();
            var tickNotes = new TickJudgeNote[difficulty.Notes.Count];
            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var note = difficulty.Notes[i];
                note.ResetPlayState();
                noteIndex[note] = i;
                byte keyNum = ResolveKeyNumber(note.Key, registerIfMissing: true);
                tickNotes[i] = new TickJudgeNote(note.StartTime.Ticks, note.EffectiveEndTime.Ticks, keyNum, note.Type == NoteType.Hold, note.JudgingRank);
            }

            var tickSections = new TickJudgeTypingSection[difficulty.TypingSections.Count];
            for (int i = 0; i < difficulty.TypingSections.Count; i++)
            {
                var section = difficulty.TypingSections[i];
                tickSections[i] = new TickJudgeTypingSection(section.StartTime.Ticks, section.EndTime.Ticks, section.Text);
            }

            tickJudge = CreateTickJudge(tickNotes, tickSections);
            var prepared = TickJudge.PrepareTypingSections(tickSections);

            chartColouring = null;
            Keyboard.ConfigureKeysForBeatmap(difficulty.Notes);
            Typing.AttachJudge(tickJudge, difficulty.TypingSections, prepared, PrepareTickJudgeForStep);

            if (difficulty.ParentSet != null)
            {
                ScoreHUD.SongTitle = $"{difficulty.ParentSet.ArtistOf(difficulty)} - {difficulty.ParentSet.TitleOf(difficulty)}";
                ScoreHUD.DifficultyName = difficulty.Name;
            }
        }

        /// <summary>
        /// Shows the chart as it stands at <paramref name="time"/> without a tick, which would judge the notes already due.
        /// </summary>
        public void ShowAt(double time)
        {
            CurrentTrackTime = time;
            clockPending = false;
        }

        public override void Update(double currentTime, double elapsedFrameTime)
        {
            base.Update(currentTime, elapsedFrameTime);
            clockPending = false;

            // Draw shows the indicator on the render clock (this clock less the audio and visual offsets), so it expires on
            // that clock: on this one a positive offset would cut its fade short.
            if (topJudgment is { } shown && EffectLifetime.IsExpired(currentTime - RenderOffsetMs, shown.SpawnTime, JudgmentIndicator.ChartLifetimeMs(PlaybackRate)))
                // Only the judgment that was checked is dropped: a newer one set by the judging thread meanwhile stays.
                Interlocked.CompareExchange(ref topJudgment, null, shown);

            lock (popupLock)
            {
                for (int i = activePopups.Count - 1; i >= 0; i--)
                {
                    if (EffectLifetime.IsExpired(currentTime, activePopups[i].SpawnTime, 700.0))
                        activePopups.RemoveAt(i);
                }

                for (int i = activeParticles.Count - 1; i >= 0; i--)
                {
                    var p = activeParticles[i];
                    if (EffectLifetime.IsExpired(currentTime, p.SpawnTime, p.LifetimeMs))
                    {
                        activeParticles.RemoveAt(i);
                        continue;
                    }

                    (p.Position, p.Velocity) = ParticleMotion.Step(p.Position, p.Velocity, elapsedFrameTime);
                }
            }

            HitSounds?.Update(InputTiming.MillisecondsToTicks(currentTime - JudgementOffsetMs), scoreProcessor.TickWindows.Miss);

            // Replay playback advances tickJudge with exact integer ticks after feeding due events for the frame,
            // preventing float-offset rounding or pre-event Update calls from expiring notes ahead of replay inputs.
            if (!replayDriven && !scoreProcessor.HasReplayOverride)
            {
                PrepareTickJudgeForStep();
                double behindMs = InputTiming.LateInputMs * PlaybackRate;
                tickJudge.AdvanceTo(InputTiming.MillisecondsToTicks(currentTime - JudgementOffsetMs - behindMs));
            }
        }

        /// <summary>
        /// Judges the play up to <paramref name="currentTime"/> and says whether no input from there on can change it
        /// (<see cref="TickJudge.EverythingJudged"/>).
        /// </summary>
        public bool EverythingJudgedBy(double currentTime)
        {
            if (currentDifficulty == null) return false;
            PrepareTickJudgeForStep();
            long judgedTicks = InputTiming.MillisecondsToTicks(currentTime - JudgementOffsetMs);
            tickJudge.AdvanceTo(judgedTicks);
            return tickJudge.EverythingJudged(judgedTicks);
        }

        /// <summary>
        /// Judges every object still unhit as a miss at <paramref name="time"/>, so that a finished play leaves no object
        /// without a judgment.
        /// </summary>
        public void MissUnjudged(double time)
        {
            if (currentDifficulty == null) return;
            PrepareTickJudgeForStep();
            drainDisplayTimeMs = time;
            try
            {
                tickJudge.DrainRemaining();
            }
            finally
            {
                drainDisplayTimeMs = null;
            }
        }

        /// <summary>The approach settings in effect, with durations stretched by the playback rate.</summary>
        private ApproachTiming CurrentTiming() => new ApproachTiming(
            skinManager.ApproachTimeMs.Value,
            skinManager.NoteFadeInMs.Value,
            skinManager.NoteFadeOutMs.Value,
            skinManager.ApproachStartScale.Value,
            skinManager.ApproachEasing.Value,
            ReplayHiddenOverride ?? skinManager.HiddenApproach.Value,
            skinManager.HiddenFadePoint.Value).Scaled(PlaybackRate);

        /// <summary>
        /// The colouring of the loaded chart and <paramref name="note"/>'s index in it, or null (index 0) when the draw thread
        /// has not built the chart's colouring yet or the note is not in the chart. Safe to call from the judging thread.
        /// </summary>
        private NoteColouring? ColouringOf(HitNote note, out int index)
        {
            index = 0;
            var coloured = chartColouring;
            if (coloured == null || coloured.Difficulty != currentDifficulty) return null;
            return noteIndex.TryGetValue(note, out index) ? coloured.Colouring : null;
        }

        private ChartColouring ColouringFor(BeatmapDifficulty difficulty)
        {
            var current = chartColouring;
            if (current != null && current.Difficulty == difficulty && !colouringChanged) return current;
            colouringChanged = false;
            var points = NoteColouring.PointsOf(difficulty);
            current = new ChartColouring(difficulty, points, new NoteColouring(difficulty.Notes, points, skinManager.CurrentNoteColouring()));
            chartColouring = current;
            return current;
        }

        private static int? WholeMs(double? ms) => ms is double value ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : null;

        // A note is drawn from a hold's earliest moment (two approaches before its start, still transparent) to the end of
        // its fade-out.
        private static bool InDrawWindow(HitNote note, double time, in ApproachTiming timing) =>
            time >= note.StartTime.TotalMilliseconds - 2.0 * timing.ApproachMs && time <= note.EffectiveEndTime.TotalMilliseconds + timing.FadeOutMs;

        public override void Draw(VeldridRenderer renderer)
        {
            var difficulty = clockPending ? null : currentDifficulty;
            double time = CurrentTrackTime - RenderOffsetMs;
            var timing = CurrentTiming();
            bool reverse = skinManager.ReverseApproachCircles.Value;

            if (difficulty != null)
            {
                // Keys light up with their notes' indicators (Rhythm Typer's appearing keys), using the reverse setting alone.
                Keyboard.ResetApproachAlphas();
                foreach (var note in difficulty.Notes)
                {
                    if (note.Type == NoteType.Typing || !InDrawWindow(note, time, timing)) continue;
                    float alpha;
                    if (note.Type == NoteType.Hold)
                    {
                        var h = ApproachGeometry.Hold(time, note.StartTime, note.EffectiveEndTime, new HoldState(false, WholeMs(note.HitTimeMs), WholeMs(note.ReleaseTimeMs), note.ReleasedWithMiss), reverse, timing, null);
                        alpha = h.Visible ? h.Opacity * Math.Min(h.HiddenOuter, h.HiddenInner) : 0f;
                    }
                    else
                    {
                        var t = ApproachGeometry.Tap(time, note.StartTime, WholeMs(note.HitTimeMs), reverse, timing, null);
                        alpha = t.Visible ? t.Opacity : 0f;
                    }
                    if (alpha > 0f) Keyboard.SetKeyApproachAlpha(note.Key, alpha);
                }
            }

            // 0. The top judgment goes under the keys, notes and particles, which draw after it.
            if (difficulty != null) DrawTopJudgment(renderer, time);

            // 1. Draw base children (Keyboard, UR Bar, Score HUD)
            base.Draw(renderer);

            if (difficulty == null) return;

            var skin = skinManager.CurrentSkin.Value;
            float shape = skin.Visual.GetShapeTypeIndex();
            float canvasScale = Math.Min(renderer.ViewportWidth / 1920f, renderer.ViewportHeight / 1080f);
            if (canvasScale <= 0.001f) canvasScale = 1f;
            float strokePx = (skin.Colors.ApproachCircleThickness > 0 ? skin.Colors.ApproachCircleThickness : 5f) * canvasScale;
            var coloured = ColouringFor(difficulty);
            ApproachStep? step = null;
            if (timing.Easing == ApproachEasing.Stepped && SnapColouring.PointAt(coloured.Points, ChartTime.FromMilliseconds(time)) is { } point)
                step = ApproachGeometry.StepInfo(point.Time, point.Bpm, point.Denominator, timing.ApproachMs);
            bool mixed = skinManager.MixedApproach.Value;
            bool combined = skinManager.CombinedApproach.Value;

            // 2. Approach indicators. Combined approach draws each note a second time in the other direction.
            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var note = difficulty.Notes[i];
                // Rhythm Typer draws no indicator for typing; its sections have their own panel.
                if (note.Type == NoteType.Typing || !InDrawWindow(note, time, timing)) continue;

                bool reversed = ApproachGeometry.Reversed(note.Type == NoteType.Hold, reverse, mixed);
                DrawApproach(renderer, note, i, reversed, time, timing, step, skin, coloured.Colouring, shape, strokePx);
                if (combined) DrawApproach(renderer, note, i, !reversed, time, timing, step, skin, coloured.Colouring, shape, strokePx);
            }

            // 3. Render Hit Explosion Particles (adopts active note shape)
            HitParticle[] particlesSnapshot;
            lock (popupLock)
            {
                particlesSnapshot = activeParticles.ToArray();
            }

            foreach (var p in particlesSnapshot)
            {
                double elapsed = time - p.SpawnTime;
                if (elapsed < 0 || elapsed > p.LifetimeMs) continue;

                float particleAlpha = 1.0f - (float)(elapsed / p.LifetimeMs);
                Quad pQuad = Quad.FromRectangle(p.Position.X - p.Size * 0.5f, p.Position.Y - p.Size * 0.5f, p.Size, p.Size);
                renderer.DrawShape(pQuad, p.Color.MultiplyAlpha(particleAlpha * Alpha), shape);
            }

            // 4. Render Hit Judgment Popups
            ActiveJudgmentPopup[] popupsSnapshot;
            lock (popupLock)
            {
                popupsSnapshot = activePopups.ToArray();
            }

            float popupSize = skinManager.JudgmentSize.Value;
            // The lift above the key scales with the text, so a larger popup grows upward instead of down over the key.
            float popupSizeFactor = JudgmentIndicator.SizeFactor(popupSize);
            foreach (var popup in popupsSnapshot)
            {
                double elapsed = time - popup.SpawnTime;
                if (elapsed < 0 || elapsed > 700.0) continue;

                float popupProgress = (float)(elapsed / 700.0);
                float popupY = popup.Position.Y - 20f * popupSizeFactor - popupProgress * 35f;
                float popupAlpha = 1.0f - popupProgress * popupProgress;

                var glyph = renderer.FontAtlas.GetOrCreateText(
                    JudgmentIndicator.Text(popup.Result, scoreProcessor.ActiveOfficialRtMode),
                    JudgmentIndicator.PopupFontSize(popupSize),
                    true);
                Vector2 textSize = new(glyph.Width, glyph.Height);
                Quad textQuad = Quad.FromRectangle(popup.Position.X - textSize.X * 0.5f, popupY, textSize.X, textSize.Y);
                renderer.DrawTexturedQuad(glyph.Texture, textQuad, JudgmentColour(skin, popup.Result).MultiplyAlpha(popupAlpha * Alpha));
            }
        }

        /// <summary>
        /// Draws gameplay in the 8-stage storyboard order (<c>docs/formats/ortb.md</c>) after stage 1 (map background):
        /// layer 0 background [camera] -> keys [camera+playfield] -> layer 1 field [camera+playfield] ->
        /// notes/rings/particles/popups/typing [camera+playfield] -> layer 2 foreground [camera] -> HUD [hud] ->
        /// layer 3 overlay [screen]. Falls back to <see cref="Draw(VeldridRenderer)"/> when storyboard args are null.
        /// </summary>
        public void Draw(VeldridRenderer renderer, StoryboardRenderer? storyboardRenderer, StoryboardFrameState? storyboardState, Action<VeldridRenderer>? drawTyping = null)
        {
            if (storyboardRenderer == null || storyboardState == null)
            {
                Draw(renderer);
                drawTyping?.Invoke(renderer);
                return;
            }

            var difficulty = clockPending ? null : currentDifficulty;
            double time = CurrentTrackTime - RenderOffsetMs;
            var timing = CurrentTiming();
            bool reverse = skinManager.ReverseApproachCircles.Value;
            if (difficulty != null) UpdateKeyApproachAlphas(difficulty, time, timing, reverse);

            float vpW = renderer.ViewportWidth, vpH = renderer.ViewportHeight;
            float canvasScale = Math.Min(vpW / StoryboardRenderer.CanvasWidth, vpH / StoryboardRenderer.CanvasHeight);
            if (canvasScale <= 0.001f) canvasScale = 1f;
            float canvasX = (vpW - StoryboardRenderer.CanvasWidth * canvasScale) * 0.5f;
            float canvasY = (vpH - StoryboardRenderer.CanvasHeight * canvasScale) * 0.5f;
            Matrix3x2 cToW = Matrix3x2.CreateScale(canvasScale) * Matrix3x2.CreateTranslation(canvasX, canvasY);
            Matrix3x2 wToC = Matrix3x2.CreateTranslation(-canvasX, -canvasY) * Matrix3x2.CreateScale(1f / canvasScale);

            Matrix3x2 camCanvas = StoryboardRenderer.BuildCameraMatrix(in storyboardState.Camera);
            Matrix3x2 pfCanvas = StoryboardRenderer.BuildPlayfieldMatrix(in storyboardState.Playfield);
            Matrix3x2 hudCanvas = StoryboardRenderer.BuildHudMatrix(in storyboardState.Hud);
            Matrix3x2 camWindow = camCanvas.IsIdentity ? Matrix3x2.Identity : wToC * camCanvas * cToW;
            Matrix3x2 pfWindow = pfCanvas.IsIdentity ? Matrix3x2.Identity : wToC * pfCanvas * cToW;
            Matrix3x2 hudWindow = hudCanvas.IsIdentity ? Matrix3x2.Identity : wToC * hudCanvas * cToW;
            float savedOpacity = renderer.Opacity;

            // Stage 2: layer 0 background [camera].
            DrawStoryboardBackdrop(renderer, storyboardRenderer, storyboardState);

            // Stages 3-5: keys, layer 1 field, notes/rings/particles/popups/typing [camera + playfield].
            float pfAlpha = Math.Clamp(storyboardState.Playfield.Alpha, 0f, 1f);
            bool pfVisible = pfAlpha > 0f &&
                storyboardState.Playfield.Scale * storyboardState.Playfield.ScaleX != 0f &&
                storyboardState.Playfield.Scale * storyboardState.Playfield.ScaleY != 0f;
            if (pfVisible)
            {
                renderer.Opacity = savedOpacity * pfAlpha;
                if (!camWindow.IsIdentity) renderer.PushTransform(camWindow);
                if (!pfWindow.IsIdentity) renderer.PushTransform(pfWindow);

                Keyboard.Draw(renderer, storyboardState);

                renderer.PushTransform(cToW);
                storyboardRenderer.DrawLayer(renderer, OrtbLayer.Field);
                renderer.PopTransform();

                if (difficulty != null)
                {
                    DrawNotesWithStoryboard(renderer, difficulty, time, timing, reverse, canvasScale, storyboardState);
                    DrawTopJudgment(renderer, time);
                    DrawPlayfieldEffects(renderer, time, skinManager.CurrentSkin.Value);
                }

                if (!pfWindow.IsIdentity) renderer.PopTransform();
                if (!camWindow.IsIdentity) renderer.PopTransform();

                if (drawTyping != null)
                {
                    renderer.SetVirtualViewport(StoryboardRenderer.CanvasWidth, StoryboardRenderer.CanvasHeight);
                    if (!camCanvas.IsIdentity) renderer.PushTransform(camCanvas);
                    if (!pfCanvas.IsIdentity) renderer.PushTransform(pfCanvas);
                    drawTyping(renderer);
                    if (!pfCanvas.IsIdentity) renderer.PopTransform();
                    if (!camCanvas.IsIdentity) renderer.PopTransform();
                    renderer.ResetViewport();
                }
                renderer.Opacity = savedOpacity;
            }

            // Stage 6: layer 2 foreground [camera].
            renderer.PushTransform(camCanvas.IsIdentity ? cToW : camCanvas * cToW);
            storyboardRenderer.DrawLayer(renderer, OrtbLayer.Foreground);
            renderer.PopTransform();

            // Stage 7: HUD (URBar + ScoreHUD) [hud].
            float hudAlpha = Math.Clamp(storyboardState.Hud.Alpha, 0f, 1f);
            if (hudAlpha > 0f &&
                storyboardState.Hud.Scale * storyboardState.Hud.ScaleX != 0f &&
                storyboardState.Hud.Scale * storyboardState.Hud.ScaleY != 0f)
            {
                renderer.Opacity = savedOpacity * hudAlpha;
                if (!hudWindow.IsIdentity) renderer.PushTransform(hudWindow);
                URBar.Draw(renderer);
                ScoreHUD.Draw(renderer);
                if (!hudWindow.IsIdentity) renderer.PopTransform();
                renderer.Opacity = savedOpacity;
            }

            // Stage 8: layer 3 overlay [screen].
            renderer.PushTransform(cToW);
            storyboardRenderer.DrawLayer(renderer, OrtbLayer.Overlay);
            renderer.PopTransform();
        }

        /// <summary>
        /// Draws the storyboard's background layer alone, which is part of the song's background (draw thread).
        /// </summary>
        public static void DrawStoryboardBackdrop(VeldridRenderer renderer, StoryboardRenderer storyboardRenderer, StoryboardFrameState storyboardState)
        {
            float vpW = renderer.ViewportWidth, vpH = renderer.ViewportHeight;
            float canvasScale = Math.Min(vpW / StoryboardRenderer.CanvasWidth, vpH / StoryboardRenderer.CanvasHeight);
            if (canvasScale <= 0.001f) canvasScale = 1f;
            Matrix3x2 cToW = Matrix3x2.CreateScale(canvasScale) * Matrix3x2.CreateTranslation(
                (vpW - StoryboardRenderer.CanvasWidth * canvasScale) * 0.5f, (vpH - StoryboardRenderer.CanvasHeight * canvasScale) * 0.5f);
            Matrix3x2 camCanvas = StoryboardRenderer.BuildCameraMatrix(in storyboardState.Camera);
            renderer.PushTransform(camCanvas.IsIdentity ? cToW : camCanvas * cToW);
            storyboardRenderer.DrawLayer(renderer, OrtbLayer.Background);
            renderer.PopTransform();
        }

        private void UpdateKeyApproachAlphas(BeatmapDifficulty difficulty, double time, in ApproachTiming timing, bool reverse)
        {
            Keyboard.ResetApproachAlphas();
            foreach (var note in difficulty.Notes)
            {
                if (note.Type == NoteType.Typing || !InDrawWindow(note, time, timing)) continue;
                float alpha;
                if (note.Type == NoteType.Hold)
                {
                    var h = ApproachGeometry.Hold(time, note.StartTime, note.EffectiveEndTime, new HoldState(false, WholeMs(note.HitTimeMs), WholeMs(note.ReleaseTimeMs), note.ReleasedWithMiss), reverse, timing, null);
                    alpha = h.Visible ? h.Opacity * Math.Min(h.HiddenOuter, h.HiddenInner) : 0f;
                }
                else
                {
                    var t = ApproachGeometry.Tap(time, note.StartTime, WholeMs(note.HitTimeMs), reverse, timing, null);
                    alpha = t.Visible ? t.Opacity : 0f;
                }
                if (alpha > 0f) Keyboard.SetKeyApproachAlpha(note.Key, alpha);
            }
        }

        private void DrawNotesWithStoryboard(VeldridRenderer renderer, BeatmapDifficulty difficulty, double time, in ApproachTiming timing,
            bool reverse, float canvasScale, StoryboardFrameState storyboardState)
        {
            var skin = skinManager.CurrentSkin.Value;
            float shape = skin.Visual.GetShapeTypeIndex();
            float strokePx = (skin.Colors.ApproachCircleThickness > 0 ? skin.Colors.ApproachCircleThickness : 5f) * canvasScale;
            var coloured = ColouringFor(difficulty);
            ApproachStep? step = null;
            if (timing.Easing == ApproachEasing.Stepped && SnapColouring.PointAt(coloured.Points, ChartTime.FromMilliseconds(time)) is { } point)
                step = ApproachGeometry.StepInfo(point.Time, point.Bpm, point.Denominator, timing.ApproachMs);
            bool mixed = skinManager.MixedApproach.Value;
            bool combined = skinManager.CombinedApproach.Value;

            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var note = difficulty.Notes[i];
                if (note.Type == NoteType.Typing || !InDrawWindow(note, time, timing)) continue;

                bool reversed = ApproachGeometry.Reversed(note.Type == NoteType.Hold, reverse, mixed);
                DrawApproachWithStoryboard(renderer, note, i, reversed, time, timing, step, skin, coloured.Colouring, shape, strokePx, canvasScale, storyboardState);
                if (combined) DrawApproachWithStoryboard(renderer, note, i, !reversed, time, timing, step, skin, coloured.Colouring, shape, strokePx, canvasScale, storyboardState);
            }
        }

        private void DrawPlayfieldEffects(VeldridRenderer renderer, double time, SkinData skin)
        {
            float shape = skin.Visual.GetShapeTypeIndex();
            HitParticle[] particlesSnapshot;
            ActiveJudgmentPopup[] popupsSnapshot;
            lock (popupLock)
            {
                particlesSnapshot = activeParticles.Count == 0 ? Array.Empty<HitParticle>() : activeParticles.ToArray();
                popupsSnapshot = activePopups.Count == 0 ? Array.Empty<ActiveJudgmentPopup>() : activePopups.ToArray();
            }

            foreach (var p in particlesSnapshot)
            {
                double elapsed = time - p.SpawnTime;
                if (elapsed < 0 || elapsed > p.LifetimeMs) continue;
                float particleAlpha = 1.0f - (float)(elapsed / p.LifetimeMs);
                Quad pQuad = Quad.FromRectangle(p.Position.X - p.Size * 0.5f, p.Position.Y - p.Size * 0.5f, p.Size, p.Size);
                renderer.DrawShape(pQuad, p.Color.MultiplyAlpha(particleAlpha * Alpha), shape);
            }

            if (popupsSnapshot.Length == 0) return;
            float popupSize = skinManager.JudgmentSize.Value;
            float popupSizeFactor = JudgmentIndicator.SizeFactor(popupSize);
            foreach (var popup in popupsSnapshot)
            {
                double elapsed = time - popup.SpawnTime;
                if (elapsed < 0 || elapsed > 700.0) continue;
                float popupProgress = (float)(elapsed / 700.0);
                float popupY = popup.Position.Y - 20f * popupSizeFactor - popupProgress * 35f;
                float popupAlpha = 1.0f - popupProgress * popupProgress;
                var glyph = renderer.FontAtlas.GetOrCreateText(
                    JudgmentIndicator.Text(popup.Result, scoreProcessor.ActiveOfficialRtMode),
                    JudgmentIndicator.PopupFontSize(popupSize),
                    true);
                Quad textQuad = Quad.FromRectangle(popup.Position.X - glyph.Width * 0.5f, popupY, glyph.Width, glyph.Height);
                renderer.DrawTexturedQuad(glyph.Texture, textQuad, JudgmentColour(skin, popup.Result).MultiplyAlpha(popupAlpha * Alpha));
            }
        }

        /// <summary>
        /// Whether a RhythmTyper play (or watched replay) draws with official Rhythm Typer judgment colours instead of
        /// Mania's 6-tier palette when the active skin does not override judgment colours.
        /// </summary>
        internal static bool UseOfficialJudgmentColours(ScoreProcessor scoreProcessor, SkinManager skinManager, bool hasRulesetOverride = false) =>
            scoreProcessor.HasReplayOverride
                ? scoreProcessor.ActiveRhythmJudgeLevel == null && !hasRulesetOverride
                : scoreProcessor.ActiveOfficialRtMode
                    || (scoreProcessor.ActiveRhythmJudgeLevel == null && scoreProcessor.JudgeLevel == null && skinManager.ShowOfficialRatings.Value);

        /// <summary>Whether this playfield currently resolves default judgment colours from the official Rhythm Typer palette.</summary>
        public bool UsesOfficialJudgmentColours => UseOfficialJudgmentColours(scoreProcessor, skinManager, URBar.HasActiveRuleset);

        /// <summary>The colour this playfield draws for <paramref name="result"/> under the active skin and scoring mode.</summary>
        public Colour4 JudgmentColour(HitResult result) => JudgmentColour(skinManager.CurrentSkin.Value, result);

        private Colour4 JudgmentColour(SkinData skin, HitResult result)
        {
            int tier = DefaultColours.JudgmentTier(result);
            if (tier < 0) return Colour4.White;
            string hex = DefaultColours.TypingJudgmentHex(skin.Colors, tier, UsesOfficialJudgmentColours);
            if (!ReferenceEquals(judgmentHexes[tier], hex))
            {
                judgmentColours[tier] = Colour4.FromHex(hex);
                judgmentHexes[tier] = hex;
            }
            return judgmentColours[tier];
        }

        /// <summary>
        /// Where the top-of-playfield judgment is centred in a viewport, in its pixels, and the canvas scale it is drawn at: it
        /// hangs from the keyboard's top centre by the judgment offset settings (see <see cref="JudgmentIndicator.Placement"/>).
        /// </summary>
        public (Vector2 Centre, float CanvasScale) TopJudgmentPlacement(float viewportWidth, float viewportHeight)
        {
            Vector2? keyboardTop = Keyboard.TryGetTopCentre(out var top) ? top : null;
            return JudgmentIndicator.Placement(keyboardTop, viewportWidth, viewportHeight,
                skinManager.JudgmentOffsetX.Value, skinManager.JudgmentOffsetY.Value);
        }

        /// <summary>
        /// Draws the top-of-playfield judgment centred where <see cref="TopJudgmentPlacement"/> puts it. The text is rasterised once per size
        /// and the pop-in scale is applied to the quad, so the animation costs no new texture per frame.
        /// </summary>
        private void DrawTopJudgment(VeldridRenderer renderer, double time)
        {
            if (!TryPlaceTopJudgment(renderer, time, out var glyph, out var origin, out var size, out var colour)) return;
            renderer.DrawTexturedQuad(glyph.Texture, Quad.FromRectangle(origin.X, origin.Y, size.X, size.Y), colour);
        }

        // Where the judgment at the top of the playfield is drawn at a moment, and in what colour; false when none shows.
        private bool TryPlaceTopJudgment(VeldridRenderer renderer, double time, out FontGlyph glyph, out Vector2 origin, out Vector2 size, out Colour4 colour)
        {
            glyph = null!;
            origin = size = default;
            colour = default;
            var shown = topJudgment;
            if (shown == null || !TopJudgmentShowsAt(time)) return false;

            double elapsed = JudgmentIndicator.ElapsedRealMs(time, shown.SpawnTime, PlaybackRate);

            float opacity = JudgmentIndicator.Alpha(elapsed) * Alpha;
            if (opacity <= 0f) return false;

            string text = JudgmentIndicator.Text(shown.Result, scoreProcessor.ActiveOfficialRtMode);
            if (text.Length == 0) return false;

            var (centre, canvasScale) = TopJudgmentPlacement(renderer.ViewportWidth, renderer.ViewportHeight);
            float wantedSize = JudgmentIndicator.FontPoints(shown.Result, skinManager.JudgmentSize.Value, canvasScale);
            // A whole-point rasterisation keeps a window being resized to a few cached sizes; the quad absorbs the remainder.
            float rasterSize = Math.Max(8f, MathF.Round(wantedSize));
            float scale = JudgmentIndicator.Scale(elapsed) * wantedSize / rasterSize;

            glyph = renderer.FontAtlas.GetOrCreateText(text, rasterSize, true);
            // Every text is capitals, so the capital span centres it vertically, as key labels do.
            Vector2 inkCentre = KeyGeometry.LabelCentreInTexture(KeyGeometry.LabelBox(text, glyph.Ink, glyph.Capital));
            origin = centre - inkCentre * scale;
            size = new Vector2(glyph.Width * scale, glyph.Height * scale);
            colour = JudgmentColour(skinManager.CurrentSkin.Value, shown.Result).MultiplyAlpha(opacity);
            return true;
        }

        /// <summary>
        /// How far across the window the keyboard and what stands around it reach (draw thread), with the keyboard's own
        /// sideways offset counted from the middle. The whole window before the keyboard's first layout pass.
        /// </summary>
        public PlayExtent ExtentFor(VeldridRenderer renderer)
        {
            float width = renderer.ViewportWidth;
            if (!Keyboard.TryGetSides(out float left, out float right))
                return new PlayExtent(0f, width, width / 2f);

            float canvasScale = Math.Min(width / 1920f, renderer.ViewportHeight / 1080f);
            var play = URBar.Including(new PlayExtent(left, right, (left + right) / 2f - skinManager.OffsetX.Value * canvasScale));
            // The judgment can be moved far to one side of the keyboard by its own settings.
            return TryPlaceTopJudgment(renderer, CurrentTrackTime - RenderOffsetMs, out _, out var origin, out var size, out _)
                ? play.Including(origin.X, origin.X + size.X)
                : play;
        }

        /// <summary>
        /// One pass of a note's approach indicator, in one direction, as Rhythm Typer draws it: a tap or catch note is a
        /// ring; a hold is two rings (its start and its end) with the area between them filled.
        /// </summary>
        private void DrawApproach(VeldridRenderer renderer, HitNote note, int index, bool reversed, double time, in ApproachTiming timing,
            ApproachStep? step, SkinData skin, NoteColouring colouring, float shape, float strokePx)
        {
            Vector2 centre = Keyboard.GetKeyCenter(note.Key);
            float keyRadius = Keyboard.GetKeyRadius(note.Key);
            var c = skin.Colors;

            if (note.Type != NoteType.Hold)
            {
                var tap = ApproachGeometry.Tap(time, note.StartTime, WholeMs(note.HitTimeMs), reversed, timing, step);
                if (!tap.Visible || tap.Opacity <= 0f) return;
                var colour = NoteColours.TapRing(c, note.Key, colouring.Simultaneous(index), colouring.Snap(index));
                DrawRing(renderer, centre, keyRadius * tap.Size, strokePx, colour.MultiplyAlpha(tap.Opacity * Alpha), shape);
                return;
            }

            var state = new HoldState(note.Holding, WholeMs(note.HitTimeMs), WholeMs(note.ReleaseTimeMs), note.ReleasedWithMiss);
            var hold = ApproachGeometry.Hold(time, note.StartTime, note.EffectiveEndTime, state, reversed, timing, step);
            if (!hold.Visible || hold.Opacity <= 0f) return;

            float outer = keyRadius * Math.Clamp(hold.Outer, 0.1f, 20f);
            // A negative inner radius is the reversed hold's release ring, growing out from the centre.
            bool releaseRing = hold.Inner < 0f;
            float inner = keyRadius * Math.Clamp(Math.Abs(hold.Inner), 0f, 20f);
            bool afterRelease = hold.Phase == HoldApproachPhase.AfterRelease;

            if (releaseRing || !afterRelease)
            {
                // An explicit 0 hides the fill, as in the game; the skin's own default is 0.6.
                float holdOpacity = Math.Clamp(c.HoldNoteOpacity, 0f, 1f);
                // Rhythm Typer fades hidden holds with a radial gradient; the shape shader has none, so the fill fades as a
                // whole by the two rings' hidden factors.
                float hidden = timing.Hidden ? (hold.HiddenOuter + hold.HiddenInner) * 0.5f : 1f;
                var fill = NoteColours.HoldFill(c, note.Key, note.Holding, colouring.SimultaneousFill(index));
                bool ring = releaseRing || inner > 0.1f;
                DrawFill(renderer, centre, outer, ring ? inner : 0f, fill.MultiplyAlpha(hold.Opacity * holdOpacity * hidden * Alpha), shape);
            }

            var startColour = NoteColours.HoldRing(c, note.Key, colouring.Simultaneous(index), colouring.Snap(index));
            var endColour = NoteColours.HoldRing(c, note.Key, colouring.Simultaneous(index, end: true), colouring.Snap(index, end: true));
            // Forward, the outer ring marks the release and the inner the press; reversed, the press ring grows first and the
            // release ring follows inside it.
            var outerColour = reversed ? (afterRelease ? endColour : startColour) : endColour;
            var innerColour = reversed ? endColour : startColour;
            DrawRing(renderer, centre, outer, strokePx, outerColour.MultiplyAlpha(hold.Opacity * hold.HiddenOuter * Alpha), shape);
            if (inner > 0.1f * keyRadius)
                DrawRing(renderer, centre, inner, strokePx, innerColour.MultiplyAlpha(hold.Opacity * hold.HiddenInner * Alpha), shape);
        }

        private void DrawApproachWithStoryboard(VeldridRenderer renderer, HitNote note, int index, bool reversed, double time, in ApproachTiming timing,
            ApproachStep? step, SkinData skin, NoteColouring colouring, float shape, float strokePx, float canvasScale, StoryboardFrameState sb)
        {
            bool hasKey = FormatKeys.TryFromPlayfield(note.Key, out byte keyNum) && keyNum < FormatKeys.KeyCount;
            OrtbKeyState sbKey = hasKey ? sb.Keys[keyNum] : OrtbKeyState.Default;
            OrtbNoteState sbNote = hasKey ? sb.Notes[keyNum] : OrtbNoteState.Default;
            OrtbRingState sbRing = hasKey ? sb.Rings[keyNum] : OrtbRingState.Default;

            float noteAlpha = Math.Clamp(sbNote.Alpha, 0f, 1f);
            if (noteAlpha <= 0f || sbNote.Scale == 0f) return;

            // Notes and rings follow the key's x/y offset, not the key's rotation or scale (docs/formats/ortb.md).
            Vector2 baseCentre = Keyboard.GetKeyCenter(note.Key);
            Vector2 centre = new(baseCentre.X + (sbKey.X + sbNote.X) * canvasScale, baseCentre.Y + (sbKey.Y + sbNote.Y) * canvasScale);
            float keyRadius = Keyboard.GetKeyRadius(note.Key);
            float ringAlpha = Math.Clamp(sbRing.Alpha, 0f, 1f);
            float effectiveStroke = sbRing.HasThicknessOverride ? sbRing.ThicknessPx * canvasScale : strokePx;
            var c = skin.Colors;

            bool pushedNote = false;
            if (sbNote.Rotation != 0f || sbNote.Scale != 1f)
            {
                Matrix3x2 noteMatrix = Matrix3x2.CreateTranslation(-centre.X, -centre.Y)
                    * Matrix3x2.CreateScale(sbNote.Scale)
                    * Matrix3x2.CreateRotation(sbNote.Rotation * (MathF.PI / 180f))
                    * Matrix3x2.CreateTranslation(centre.X, centre.Y);
                renderer.PushTransform(noteMatrix);
                pushedNote = true;
            }

            try
            {
                if (note.Type != NoteType.Hold)
                {
                    var tap = ApproachGeometry.Tap(time, note.StartTime, WholeMs(note.HitTimeMs), reversed, timing, step);
                    if (!tap.Visible || tap.Opacity <= 0f || ringAlpha <= 0f || sbRing.Scale == 0f) return;
                    Colour4 baseCol = NoteColours.TapRing(c, note.Key, colouring.Simultaneous(index), colouring.Snap(index));
                    Colour4 colour = sbRing.Color.ResolveOverride(baseCol.MultiplyAlpha(tap.Opacity * Alpha * noteAlpha * ringAlpha));
                    DrawScaledRing(renderer, centre, keyRadius * tap.Size, sbRing.Scale, effectiveStroke, colour, shape);
                    return;
                }

                var state = new HoldState(note.Holding, WholeMs(note.HitTimeMs), WholeMs(note.ReleaseTimeMs), note.ReleasedWithMiss);
                var hold = ApproachGeometry.Hold(time, note.StartTime, note.EffectiveEndTime, state, reversed, timing, step);
                if (!hold.Visible || hold.Opacity <= 0f) return;

                float outer = keyRadius * Math.Clamp(hold.Outer, 0.1f, 20f);
                bool releaseRing = hold.Inner < 0f;
                float inner = keyRadius * Math.Clamp(Math.Abs(hold.Inner), 0f, 20f);
                bool afterRelease = hold.Phase == HoldApproachPhase.AfterRelease;

                if (releaseRing || !afterRelease)
                {
                    float holdOpacity = Math.Clamp(c.HoldNoteOpacity, 0f, 1f);
                    float hidden = timing.Hidden ? (hold.HiddenOuter + hold.HiddenInner) * 0.5f : 1f;
                    Colour4 baseFill = NoteColours.HoldFill(c, note.Key, note.Holding, colouring.SimultaneousFill(index));
                    Colour4 fill = sbNote.Fill.ResolveOverride(baseFill.MultiplyAlpha(hold.Opacity * holdOpacity * hidden * Alpha * noteAlpha));
                    bool ring = releaseRing || inner > 0.1f;
                    DrawFill(renderer, centre, outer, ring ? inner : 0f, fill, shape);
                }

                if (ringAlpha <= 0f || sbRing.Scale == 0f) return;
                Colour4 startCol = sbRing.Color.ResolveOverride(NoteColours.HoldRing(c, note.Key, colouring.Simultaneous(index), colouring.Snap(index)));
                Colour4 endBase = sbRing.Color.ResolveOverride(NoteColours.HoldRing(c, note.Key, colouring.Simultaneous(index, end: true), colouring.Snap(index, end: true)));
                Colour4 endCol = sbRing.ColorEnd.ResolveOverride(endBase);
                Colour4 outerCol = reversed ? (afterRelease ? endCol : startCol) : endCol;
                Colour4 innerCol = reversed ? endCol : startCol;
                DrawScaledRing(renderer, centre, outer, sbRing.Scale, effectiveStroke, outerCol.MultiplyAlpha(hold.Opacity * hold.HiddenOuter * Alpha * noteAlpha * ringAlpha), shape);
                if (inner > 0.1f * keyRadius)
                    DrawScaledRing(renderer, centre, inner, sbRing.Scale, effectiveStroke, innerCol.MultiplyAlpha(hold.Opacity * hold.HiddenInner * Alpha * noteAlpha * ringAlpha), shape);
            }
            finally
            {
                if (pushedNote) renderer.PopTransform();
            }
        }

        private static void DrawScaledRing(VeldridRenderer renderer, Vector2 centre, float baseRadius, float ringScale, float strokePx, Colour4 colour, float shape)
        {
            if (ringScale == 0f) return;
            float radius = baseRadius * MathF.Abs(ringScale);
            if (ringScale < 0f)
            {
                renderer.PushTransform(Matrix3x2.CreateTranslation(-centre.X, -centre.Y) * Matrix3x2.CreateScale(-1f) * Matrix3x2.CreateTranslation(centre.X, centre.Y));
                try { DrawRing(renderer, centre, radius, strokePx, colour, shape); }
                finally { renderer.PopTransform(); }
            }
            else
            {
                DrawRing(renderer, centre, radius, strokePx, colour, shape);
            }
        }

        /// <summary>
        /// Strokes the key's shape around <paramref name="centre"/> with the stroke's centre line at <paramref name="radius"/>
        /// and a constant width of <paramref name="strokePx"/>, as the game strokes its approach paths
        /// (see <see cref="KeyGeometry.StrokeQuad"/> for the shader conversion).
        /// </summary>
        private static void DrawRing(VeldridRenderer renderer, Vector2 centre, float radius, float strokePx, Colour4 colour, float shape)
        {
            if (radius <= 0f || strokePx <= 0f || colour.A <= 0f) return;
            // A tiny ring reads as a dot: StrokeQuad caps the thickness, so the outline never fills the quad.
            var (quad, thickness) = KeyGeometry.StrokeQuad(radius, strokePx, shape);
            renderer.DrawShape(Quad.FromRectangle(centre.X - quad * 0.5f, centre.Y - quad * 0.5f, quad, quad), colour, shape, -thickness);
        }

        /// <summary>Fills the key's shape out to <paramref name="outer"/>, leaving a hole out to <paramref name="inner"/> when it is above zero.</summary>
        private static void DrawFill(VeldridRenderer renderer, Vector2 centre, float outer, float inner, Colour4 colour, float shape)
        {
            if (outer <= 0f || inner >= outer || colour.A <= 0f) return;
            float quad = KeyGeometry.FillQuadSide(outer, shape);
            float cutout = inner > 0f ? inner / outer : 0f;
            renderer.DrawShape(Quad.FromRectangle(centre.X - quad * 0.5f, centre.Y - quad * 0.5f, quad, quad), colour, shape, cutout);
        }
    }
}
