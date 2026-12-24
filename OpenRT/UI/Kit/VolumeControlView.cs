using System;
using OpenRT.Audio;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Draws the volume control: a card of four dials with their names, the master dial larger and carrying the mute button.
    /// The caller fades it by setting the renderer's opacity around the call; the places are in <see cref="VolumeControlLayout"/>.
    /// </summary>
    public static class VolumeControlView
    {
        private const float MuteIconSize = 22f;

        /// <summary>
        /// Draws the card for a canvas <paramref name="canvasHeight"/> tall with its left edge at <paramref name="cardLeft"/>
        /// (see <see cref="VolumeControlLayout.CardLeft"/>).
        /// </summary>
        public static void Draw(UiPainter p, float canvasHeight, VolumeControlSnapshot control, float cardLeft = VolumeControlLayout.CardX)
        {
            p.Panel(VolumeControlLayout.Card(canvasHeight, cardLeft));
            foreach (var meter in Enum.GetValues<VolumeMeter>()) DrawMeter(p, canvasHeight, cardLeft, control, meter);
        }

        private static void DrawMeter(UiPainter p, float canvasHeight, float cardLeft, VolumeControlSnapshot control, VolumeMeter meter)
        {
            var c = p.Skin.Colours;
            var plate = VolumeControlLayout.Plate(meter, canvasHeight, cardLeft);
            var centre = VolumeControlLayout.MeterCentre(meter, canvasHeight, cardLeft);
            bool master = meter == VolumeMeter.Master;
            bool selected = control.Selected == meter;
            bool muted = master && control.Muted;
            double level = control.LevelOf(meter);

            // Everything on the plate is mixed against the plate's own tint, not the card's, so a selected plate stays one even color.
            var under = p.PanelFace().Fill;
            if (selected)
            {
                float radius = Math.Min(p.Skin.Shape.Radius, 14f);
                under = UiPainter.Over(c.AccentWash(under, 0.14f, c.Muted), under);
                p.Fill(plate, under, radius);
                p.Outline(plate, radius, 2f, c.Accent);
            }

            // On the master dial the value sits a little high, clear of the mute button in the ring's gap, and higher still when the "Muted" line goes under it.
            float valueOffsetY = master ? (muted ? -10f : -6f) : 0f;
            p.VolumeDial(centre.X, centre.Y, VolumeControlLayout.DiameterOf(meter), level, selected, muted, under, valueOffsetY);

            if (master) DrawMuteButton(p, canvasHeight, cardLeft, control, under);

            p.TextMiddle(NameOf(meter), centre.X, plate.Bottom - VolumeControlLayout.PlateInset - VolumeControlLayout.NameSize / 2f - 1f,
                VolumeControlLayout.NameSize, selected ? c.Text : c.Muted, FontFace.Text, selected ? FontWeight.Bold : FontWeight.Medium, TextAlign.Centre);
        }

        private static string NameOf(VolumeMeter meter) => meter switch
        {
            VolumeMeter.Master => Texts.Settings.OverallVolume(),
            VolumeMeter.Music => Texts.Settings.MusicVolume(),
            VolumeMeter.Hitsounds => Texts.Settings.HitSoundVolume(),
            VolumeMeter.Buttons => Texts.Settings.MenuClickVolume(),
            _ => throw new ArgumentOutOfRangeException(nameof(meter), meter, "ERR_VOLUME_UNKNOWN_METER")
        };

        private static void DrawMuteButton(UiPainter p, float canvasHeight, float cardLeft, VolumeControlSnapshot control, Colour4 under)
        {
            var c = p.Skin.Colours;
            var centre = VolumeControlLayout.MuteButtonCentre(canvasHeight, cardLeft);
            var master = VolumeControlLayout.MeterCentre(VolumeMeter.Master, canvasHeight, cardLeft);
            const float radius = VolumeControlLayout.MuteButtonRadius;

            if (control.Muted) p.TextMiddle(Texts.Common.SoundSilenced(), master.X, master.Y + 22f, 15f, c.Danger, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);

            var face = control.Muted ? UiPainter.Over(c.Danger.MultiplyAlpha(0.18f), under) : UiPainter.Over(c.Text.MultiplyAlpha(0.10f), under);
            p.Circle(centre.X, centre.Y, radius, face);
            p.Ring(centre.X, centre.Y, radius, 1.5f, UiPainter.Over(c.Edge, under));

            if (control.Muted)
            {
                // The cut is the button face, so the slash stands apart from the speaker body.
                p.SpeakerMutedIcon(centre.X, centre.Y, MuteIconSize, c.Danger, face);
                return;
            }
            p.SpeakerIcon(centre.X, centre.Y, MuteIconSize, WavesFor(control.Master), c.Text);
        }

        /// <summary>The sound waves the speaker shows for a master level: none for silence, then one per third of the range.</summary>
        public static int WavesFor(int masterPercent) =>
            masterPercent <= 0 ? 0 : Math.Clamp((masterPercent * UiPainter.SpeakerWaveCount + 99) / 100, 1, UiPainter.SpeakerWaveCount);
    }
}
