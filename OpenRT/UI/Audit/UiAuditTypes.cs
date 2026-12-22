using System.Collections.Generic;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;

namespace OpenRT.UI.Audit
{
    /// <summary>What a drawn text is for, which decides how serious it is when the text is cut to fit.</summary>
    public enum UiTextRole
    {
        /// <summary>Any other text: a song title cut in a list is on purpose.</summary>
        Text,

        /// <summary>The value a dropdown shows or lists.</summary>
        DropdownValue,

        /// <summary>The label of a settings row.</summary>
        RowLabel,

        /// <summary>The label of a button.</summary>
        Button
    }

    /// <summary>What lies behind a text.</summary>
    public enum UiBackgroundKind
    {
        /// <summary>No fill drawn through the painter contains the text, so the colour behind it is not known.</summary>
        Unknown,

        /// <summary>One opaque colour.</summary>
        Flat,

        /// <summary>A picture: map art, a backdrop, an art placeholder, or text drawn over art.</summary>
        Image,

        /// <summary>A colour gradient.</summary>
        Gradient,

        /// <summary>A modal's dim layer, covering the whole canvas, was drawn over the text afterwards: the text is not what the player is meant to read.</summary>
        BehindOverlay
    }

    /// <summary>The colour behind a text. <see cref="Colour"/> is meaningful for <see cref="UiBackgroundKind.Flat"/> only and is opaque.</summary>
    public readonly record struct UiBackground(UiBackgroundKind Kind, Colour4 Colour)
    {
        public static UiBackground Unknown => new(UiBackgroundKind.Unknown, Colour4.Transparent);

        public static UiBackground Image => new(UiBackgroundKind.Image, Colour4.Transparent);

        public static UiBackground Gradient => new(UiBackgroundKind.Gradient, Colour4.Transparent);

        public static UiBackground BehindOverlay => new(UiBackgroundKind.BehindOverlay, Colour4.Transparent);

        public static UiBackground Flat(Colour4 colour) => new(UiBackgroundKind.Flat, colour);

        /// <summary>Whether a contrast ratio can be worked out against this background.</summary>
        public bool IsFlat => Kind == UiBackgroundKind.Flat;
    }

    /// <summary>
    /// One text as it was drawn in a frame. <paramref name="Box"/> is the line box on the 1920x1080 canvas;
    /// <paramref name="Colour"/> is the colour the viewer sees, after the text's own transparency and any dimming drawn over it
    /// (opaque whenever <paramref name="Background"/> is flat). <paramref name="Inactive"/> marks text a scrim has dimmed.
    /// <paramref name="Original"/> is the text before it was cut, when <paramref name="Cut"/>.
    /// </summary>
    public sealed record UiTextRecord(
        string Text,
        RectangleF Box,
        float FontSize,
        FontFace Face,
        FontWeight Weight,
        float BodyHeight,
        Colour4 Colour,
        UiBackground Background,
        bool Inactive,
        bool Cut,
        string? Original,
        UiTextRole Role);

    /// <summary>How serious a finding is.</summary>
    public enum UiSeverity
    {
        /// <summary>Breaks a minimum.</summary>
        Fail,

        /// <summary>Under a recommended value, or a cut in a place that should not cut.</summary>
        Warn,

        /// <summary>Worth knowing, never changes a score.</summary>
        Info,

        /// <summary>Left out of the audit: the check cannot be made yet.</summary>
        NotChecked
    }

    /// <summary>One element an audit has something to say about.</summary>
    /// <param name="Measured">The value found (font size, body height or contrast ratio); 0 when the finding has no number.</param>
    /// <param name="Threshold">The value it was held against.</param>
    /// <param name="Rule">The name of the threshold in the rules (<see cref="UiAuditRules.Describe"/>), whose line gives its source.</param>
    /// <param name="Group">A short label shared by findings of the same kind, so a report can fold them into one line.</param>
    /// <param name="Detail">What is specific to this element.</param>
    public sealed record UiFinding(
        string AuditId,
        UiSeverity Severity,
        string Text,
        RectangleF Box,
        double Measured,
        double Threshold,
        string Unit,
        string Rule,
        string Group,
        string Detail);

    /// <summary>What one audit did in one shot: how many elements it checked and what it found.</summary>
    public sealed record UiAuditTally(string AuditId, int Checked, int Fail, int Warn, int Info, int NotChecked)
    {
        public bool Applies => Checked > 0;
    }

    /// <summary>The score of a category, 0 to 100, or null when nothing in it was measured.</summary>
    public sealed record UiCategoryScore(string Category, double? Score);

    /// <summary>The audit of one shot.</summary>
    /// <param name="Unattributed">Texts drawn through a line the recorder did not see being fetched; they are not audited.</param>
    public sealed record UiShotAudit(
        string Shot,
        int TextCount,
        int Unattributed,
        IReadOnlyList<UiFinding> Findings,
        IReadOnlyList<UiAuditTally> Audits,
        IReadOnlyList<UiCategoryScore> Scores);

    /// <summary>The audit of a whole run: every shot and the rules they were held to.</summary>
    public sealed record UiRunAudit(UiAuditRules Rules, IReadOnlyList<UiShotAudit> Shots);
}
