using System;
using System.Collections.Generic;
using System.Threading;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Mods;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT
{
    // The game's side of charts with sounds of their own, those made of them and those with hit sounds: which sounds and
    // music such a chart gets, and the wait for them.
    public partial class Game
    {
        private ChartSoundLoader? chartSoundLoader;
        private ChartSoundLoader ChartSounds => chartSoundLoader ??= new ChartSoundLoader(audioManager);

        // The last track made from a chart's mixed sounds, and which mix that was.
        private AudioTrack? soundsTrack;
        private int soundsTrackVersion;
        // A play that is up but not started, because its sounds are still loading. Read by the draw thread.
        private volatile bool awaitingSounds;
        private PlayStart awaitedStart;

        private bool PlaysSoundMix => currentTrack != null && ReferenceEquals(currentTrack, soundsTrack);

        // Whether the track is a chart's preview clip, or the music of a chart that has one.
        private bool PlaysClip => currentTrack != null && !PlaysSoundMix && currentDifficulty is { } diff && BeatmapSet.ClipOf(diff) != null;

        // What the last chart asked for says of its hit sounds, so that asking again each tick reads no note and gives the
        // same plan, which the loader and the playfield must share.
        private (List<HitNote>? Notes, int Count, bool HasMapFiles, HitSoundPlan? Plan) hitSoundPlan;

        private HitSoundPlan? HitSoundsOf(BeatmapSet set, BeatmapDifficulty diff)
        {
            if (diff.Mode != GameMode.Typing) return null;
            bool hasMapFiles = set.Meta.HasCustomHitsounds;
            if (ReferenceEquals(hitSoundPlan.Notes, diff.Notes) && hitSoundPlan.Count == diff.Notes.Count && hitSoundPlan.HasMapFiles == hasMapFiles)
                return hitSoundPlan.Plan;
            var plan = HitSoundPlan.Of(diff, hasMapFiles);
            hitSoundPlan = (diff.Notes, diff.Notes.Count, hasMapFiles, plan);
            return plan;
        }

        /// <summary>The sounds a chart needs, for a play of it or for its preview in song select; null for none.</summary>
        private ChartSoundRequest? SoundRequest(BeatmapSet set, BeatmapDifficulty diff, bool forPlay)
        {
            if (HitSoundsOf(set, diff) is { } hitSounds) return ChartSoundRequest.OfHitSounds(set, diff, hitSounds);
            // Song select plays a chart's preview clip in place of its sounds, so it loads none of them.
            if (!NoteSounds.PlaysNoteSounds(diff) || (!forPlay && BeatmapSet.ClipOf(diff) != null)) return null;
            // A watched replay is played with its own speed and mods, not with the ones selected now.
            // Pitch is not stored in replays and always follows the viewer's setting.
            var replay = activeReplayPlayer;
            bool noLongNotes = replay == null
                ? modManager.IsModActive(VsrgModIds.NoLongNotes)
                : VsrgChartTransforms.TryParseFromMods(replay.Replay.Mods, out var recorded) && recorded.NoLongNotes;
            // Key sounds are rebuilt for the chosen playback speed only when gameplay starts; Song Select keeps
            // the preview mix at normal speed and scales playback rate on the track itself.
            double rate = forPlay ? (replay?.PlaybackRate ?? PlaybackRate) : PlaybackSpeed.DefaultRate;
            bool preservePitch = PreservePitch;
            bool notesInMusic = forPlay && (replay != null || modManager.IsModActive("autoplay"));
            return ChartSoundRequest.Of(set, diff, noLongNotes, rate, preservePitch, notesInMusic);
        }

        /// <summary>
        /// The music of a chart that is applied at once, or null when it gets none yet or <paramref name="listening"/> to the
        /// music player. A chart that plays no music file never gets the set's, which is one of its sounds.
        /// </summary>
        private AudioTrack? OpenChartMusic(BeatmapSet set, BeatmapDifficulty diff, bool listening, bool play)
        {
            // Opened before the sounds are asked for: a chart whose clip cannot be decoded is left to its sounds.
            AudioTrack? clip = listening || play ? null : OpenClip(diff);
            ChartSounds.Want(SoundRequest(set, diff, play));
            ChartSounds.Update();
            if (listening) return null;
            if (clip != null) return clip;
            if (!diff.PlaysNoMusic) return audioManager.LoadMusic(set, diff);
            return ChartSounds.IsReady ? OpenSoundMix() : null;
        }

        // The chart's preview clip, or null when it has none. One that cannot be decoded is dropped from the chart, so that
        // song select goes on as for a chart without one (any thread).
        private AudioTrack? OpenClip(BeatmapDifficulty diff)
        {
            if (diff.Song is not { ClipPath: { } path } song) return null;
            var track = audioManager.LoadTrack(path);
            // Without an audio device no file opens, which says nothing about the file.
            if (track == null && audioManager.HasOutput)
            {
                Console.WriteLine($"[WARN] ERR_AUDIO_CLIP_UNREADABLE: {path}");
                song.ClipPath = null;
            }
            return track;
        }

        private AudioTrack? OpenSoundMix()
        {
            byte[]? music = ChartSounds.Music;
            soundsTrack = music == null ? null : audioManager.LoadTrack(music);
            soundsTrackVersion = ChartSounds.MusicVersion;
            return soundsTrack;
        }

        // The play is on screen with its clock held before the start until the sounds are there.
        private void AwaitSounds(PlayStart start)
        {
            awaitedStart = start;
            awaitingSounds = true;
            leadIn?.Pause();
        }

        private void StartAwaitedPlay()
        {
            awaitingSounds = false;
            // The light waits for an open pause menu to close.
            if (!paused) retry.Ready();
            if (currentBeatmapSet is not { } set) return;
            // A chart with hit sounds has its music already, and only its clock was held.
            if (currentDifficulty is { PlaysNoMusic: false })
            {
                if (!paused) leadIn?.Resume();
                return;
            }
            double rate = activeReplayPlayer?.PlaybackRate ?? PlaybackRate;
            currentTrack = OpenSoundMix();
            currentTrackSetKey = currentTrack != null ? set.SetKey : null;
            currentTrackSongKey = currentTrack != null ? set.SongKeyOf(currentDifficulty) : null;
            // The output can have gone while the sounds were loading.
            musicOwed = currentTrack == null && !audioManager.HasOutput;
            currentTrack?.SetRate(rate, PreservePitch);
            StartLeadIn(songClock = NewSongClock(currentTrack, rate), awaitedStart);
            // The player opened the pause menu while waiting, and closes it to begin.
            if (paused) leadIn!.Pause();
        }

        // Ends a wait and silences the note sounds, for a play that starts or ends.
        private void EndChartSoundPlay()
        {
            awaitingSounds = false;
            chartSoundLoader?.StopAll();
        }

        // Rebuilds key sounds when the pitch setting changes on a chart with note sounds.
        private void RefreshChartSoundsForPitch()
        {
            if (chartSoundLoader == null || currentBeatmapSet is not { } set || currentDifficulty is not { } diff)
                return;
            if (currentScreen == ScreenState.SongSelect && !SelectionPending)
            {
                chartSoundLoader.Want(SoundRequest(set, diff, forPlay: false));
                chartSoundLoader.Update();
            }
            else if (currentScreen == ScreenState.Gameplay)
            {
                chartSoundLoader.Want(SoundRequest(set, diff, forPlay: true));
                chartSoundLoader.Update();
            }
        }

        // Whether a newer selection than the chart applied is still to come.
        private bool SelectionPending => previewWanted != null || Volatile.Read(ref previewGeneration) != Volatile.Read(ref previewAppliedGeneration);

        /// <summary>Follows the loading of the current chart's sounds and hands them on when they are there (update thread, each tick).</summary>
        private void UpdateChartSounds()
        {
            // The mods can change under a chart in song select; a play keeps what it started with.
            if (currentScreen == ScreenState.SongSelect && !SelectionPending
                && currentBeatmapSet is { } set && currentDifficulty is { } diff)
            {
                ChartSounds.Want(SoundRequest(set, diff, forPlay: false));
            }
            if (chartSoundLoader is not { } sounds) return;
            sounds.Update();
            if (!sounds.IsReady) return;
            // A play about to be given up for a retry is not started any more.
            if (awaitingSounds)
            {
                if (!retryPending && !retryVerifying) StartAwaitedPlay();
            }
            else if (currentScreen == ScreenState.SongSelect) AttachPreviewMix();
        }

        // Gives song select the chart's mix once it is made, or the newer one in place of the mix that plays.
        private void AttachPreviewMix()
        {
            if (SelectionPending || currentBeatmapSet is not { } set || currentDifficulty is not { } diff
                || !NoteSounds.PlaysNoteSounds(diff) || BeatmapSet.ClipOf(diff) != null || musicPlayer?.IsListening == true)
            {
                return;
            }
            double rate = PlaybackRate;
            if (ChartSounds.Music == null)
            {
                // Nothing is to be had for this chart, so the mix of the difficulty before must not stand in for it.
                if (PlaysSoundMix)
                {
                    LeaveTrack();
                    masterClock.ChangeSource(songClock = new SongClock(null, rate));
                }
                return;
            }
            // A mix that could not be opened is not tried again on every update.
            if (soundsTrackVersion == ChartSounds.MusicVersion && (PlaysSoundMix || soundsTrack == null)) return;

            // A mix that already plays is another difficulty of the song or the same one with its notes, so it goes on.
            AudioTrack? playing = PlaysSoundMix && currentTrackSongKey == set.SongKeyOf(diff) ? currentTrack : null;
            if (currentTrack != null && playing == null) return;
            double? position = playing?.CurrentTime;
            bool pausedByPlayer = playing != null && songMusic.Paused;
            // Where the music was before the song was opened again, which there was no mix to take up with until now.
            if (previewResume is { } resume && ReferenceEquals(resume.Set, set) && resume.SongId == BeatmapSet.SongIdOf(diff))
            {
                position = resume.PositionMs;
                pausedByPlayer = resume.Paused;
            }
            if (OpenSoundMix() is not { } track) return;
            if (playing != null) ReleaseTrack();
            previewResume = null;

            currentTrack = track;
            currentTrackSetKey = set.SetKey;
            currentTrackSongKey = set.SongKeyOf(diff);
            track.SetRate(rate, PreservePitch);
            scoreProcessor.SpeedMultiplier = rate;
            songClock = new SongClock(track, rate);
            masterClock.ChangeSource(track);
            songMusic.Begin(track, set.PreviewMsOf(diff), MusicClockMs(), position);
            if (pausedByPlayer) songMusic.Pause(track);
            if (musicScreen?.IsOpen == true) SettleMusic();
        }

        // Whether song select has no music only because the chart's mix is still being made.
        private bool AwaitsPreviewMix() =>
            currentScreen == ScreenState.SongSelect && currentTrack == null && currentDifficulty is { } diff
            && NoteSounds.PlaysNoteSounds(diff) && BeatmapSet.ClipOf(diff) == null
            && chartSoundLoader is { IsReady: false } && musicPlayer?.IsListening != true;

        private void DrawSoundWait(SkinData skin)
        {
            if (!awaitingSounds) return;
            var accent = skin.Colors.Accent;
            float width = 260f, height = 64f;
            float x = (renderer.ViewportWidth - width) / 2f, y = renderer.ViewportHeight * 0.3f;
            renderer.DrawCard(Quad.FromRectangle(x, y, width, height), new Colour4(0.04f, 0.05f, 0.09f, 0.85f), accent.MultiplyAlpha(0.6f), 8f, 1.5f);
            var label = renderer.FontAtlas.GetOrCreateText(Texts.Play.SoundsBusy(), 16f, true);
            renderer.DrawTexturedQuad(label.Texture, Quad.FromRectangle(x + (width - label.Width) / 2f, y + (height - label.Height) / 2f, label.Width, label.Height), Colour4.White);
        }
    }
}
