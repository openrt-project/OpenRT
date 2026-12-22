using System;
using System.Numerics;
using OpenRT.Audio;
using OpenRT.Graphics;
using OpenRT.UI.Screens;

namespace OpenRT.UI.Kit
{
    /// <summary>What a point is over on the volume control.</summary>
    public enum VolumeHitKind
    {
        /// <summary>Not over the card.</summary>
        Outside,

        /// <summary>Over the card, but not over a meter or the mute button.</summary>
        Card,

        /// <summary>Over the plate of <see cref="VolumeHit.Meter"/>.</summary>
        Meter,

        /// <summary>Over the master meter's mute button.</summary>
        Mute
    }

    /// <summary>The result of <see cref="VolumeControlLayout.Hit"/>; <see cref="Meter"/> is meaningful for <see cref="VolumeHitKind.Meter"/> only.</summary>
    public readonly record struct VolumeHit(VolumeHitKind Kind, VolumeMeter Meter = VolumeMeter.Master)
    {
        public static readonly VolumeHit Outside = new(VolumeHitKind.Outside);
    }

    /// <summary>
    /// Where the volume control's card, meters and mute button are. The card hangs at the left edge of the window, moved clear of
    /// song select's menu rail while that is shown (see <see cref="CardLeft"/>), and is centered
    /// vertically, on the same canvas the toasts use: the window divided by the scale that fits 1920 by 1080 into it, with no
    /// letterbox margins, so the card keeps its size and its place at any window shape. The drawing and the pointer hit test both
    /// read this one layout, so what is drawn is what is clickable.
    /// </summary>
    public static class VolumeControlLayout
    {
        public const float CardX = 24f;
        public const float CardWidth = 200f;

        public const float CardPadding = 12f;
        public const float PlateGap = 8f;
        public const float PlateInset = 8f;
        public const float NameSize = 17f;
        public const float MasterDiameter = 150f;
        public const float MeterDiameter = 116f;
        public const float MuteButtonRadius = 20f;

        // A press that just misses the round button still counts: it is small, and a missed press would select the meter instead.
        private const float MuteHitRadius = 24f;

        private static readonly VolumeMeter[] Meters = Enum.GetValues<VolumeMeter>();

        /// <summary>The meter's ring, which is also what <see cref="UiPainter.VolumeDial"/> takes as its size.</summary>
        public static float DiameterOf(VolumeMeter meter) => meter == VolumeMeter.Master ? MasterDiameter : MeterDiameter;

        /// <summary>The scale from window units to the control's canvas units.</summary>
        public static float CanvasScale(float windowWidth, float windowHeight) =>
            Math.Min(windowWidth / SongSelectScreen.CanvasWidth, windowHeight / SongSelectScreen.CanvasHeight);

        /// <summary>The height of the control's canvas for a window <paramref name="windowHeight"/> tall.</summary>
        public static float CanvasHeight(float windowWidth, float windowHeight) => windowHeight / CanvasScale(windowWidth, windowHeight);

        private static float PlateHeight(VolumeMeter meter) => DiameterOf(meter) + PlateInset * 2f + PlateGap + NameSize + 4f;

        private static float CardHeight()
        {
            float height = CardPadding * 2f + PlateGap * (Meters.Length - 1);
            foreach (var meter in Meters) height += PlateHeight(meter);
            return height;
        }

        /// <summary>
        /// The card's left edge on a canvas <paramref name="canvasWidth"/> wide: <see cref="CardX"/>, at the window's edge,
        /// unless the menu rail is shown there. The card never covers the rail, whose buttons it would take the clicks of, so
        /// it then goes just right of the rail on a window too narrow to hold it left of the rail.
        /// </summary>
        public static float CardLeft(float canvasWidth, bool menuRailShown)
        {
            if (!menuRailShown) return CardX;
            // Song select is letterboxed, so on a wider window its menu rail starts this far in.
            float railLeft = Math.Max(0f, (canvasWidth - SongSelectScreen.CanvasWidth) / 2f);
            return railLeft >= CardX * 2f + CardWidth ? CardX : railLeft + MenuRail.Width + CardX;
        }

        /// <summary>
        /// The card, centered vertically on a canvas <paramref name="canvasHeight"/> tall, its left edge at
        /// <paramref name="cardLeft"/> (see <see cref="CardLeft"/>).
        /// </summary>
        public static RectangleF Card(float canvasHeight, float cardLeft = CardX)
        {
            float height = CardHeight();
            return new RectangleF(cardLeft, (canvasHeight - height) / 2f, CardWidth, height);
        }

        /// <summary>The plate behind one meter and its name; it lights up when the meter is selected.</summary>
        public static RectangleF Plate(VolumeMeter meter, float canvasHeight, float cardLeft = CardX)
        {
            var card = Card(canvasHeight, cardLeft);
            float y = card.Y + CardPadding;
            foreach (var other in Meters)
            {
                if (other == meter) break;
                y += PlateHeight(other) + PlateGap;
            }
            return new RectangleF(card.X + CardPadding, y, card.Width - CardPadding * 2f, PlateHeight(meter));
        }

        /// <summary>The center of a meter's ring.</summary>
        public static Vector2 MeterCentre(VolumeMeter meter, float canvasHeight, float cardLeft = CardX)
        {
            var plate = Plate(meter, canvasHeight, cardLeft);
            return new Vector2(plate.X + plate.Width / 2f, plate.Y + PlateInset + DiameterOf(meter) / 2f);
        }

        /// <summary>The center of the mute button, in the open gap at the bottom of the master ring.</summary>
        public static Vector2 MuteButtonCentre(float canvasHeight, float cardLeft = CardX)
        {
            var centre = MeterCentre(VolumeMeter.Master, canvasHeight, cardLeft);
            return new Vector2(centre.X, centre.Y + MasterDiameter * 0.37f);
        }

        /// <summary>What <paramref name="canvasPoint"/>, in the control's canvas units, is over for a canvas <paramref name="canvasHeight"/> tall.</summary>
        public static VolumeHit HitCanvas(Vector2 canvasPoint, float canvasHeight, float cardLeft = CardX)
        {
            if (!Card(canvasHeight, cardLeft).Contains(canvasPoint)) return VolumeHit.Outside;
            if (Vector2.Distance(canvasPoint, MuteButtonCentre(canvasHeight, cardLeft)) <= MuteHitRadius) return new VolumeHit(VolumeHitKind.Mute);
            foreach (var meter in Meters)
            {
                if (Plate(meter, canvasHeight, cardLeft).Contains(canvasPoint)) return new VolumeHit(VolumeHitKind.Meter, meter);
            }
            return new VolumeHit(VolumeHitKind.Card);
        }

        /// <summary>What a pointer at <paramref name="windowPoint"/> is over, for a window of the given size, both in window units.</summary>
        public static VolumeHit Hit(Vector2 windowPoint, float windowWidth, float windowHeight, bool menuRailShown)
        {
            if (windowWidth <= 0f || windowHeight <= 0f) return VolumeHit.Outside;
            float scale = CanvasScale(windowWidth, windowHeight);
            return HitCanvas(windowPoint / scale, windowHeight / scale, CardLeft(windowWidth / scale, menuRailShown));
        }
    }
}
