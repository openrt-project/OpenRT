using OpenRT.Graphics.Textures;

namespace OpenRT.UI.Kit
{
    /// <summary>Where a piece of map art stands, as the screen drawing it needs to know.</summary>
    public enum ArtState
    {
        /// <summary>Not available yet: waiting to be unpacked, to be asked for by a worker, or to be uploaded. The art may still arrive.</summary>
        Loading,

        /// <summary>The song has no art, or its file cannot be read. It will not arrive without a new request.</summary>
        Missing,

        /// <summary>The texture exists and can be drawn.</summary>
        Ready
    }

    /// <summary>What one art area draws this frame.</summary>
    /// <param name="Texture">The art to draw; null while <paramref name="State"/> is not <see cref="ArtState.Ready"/> unless a slot keeps its previous texture during a brief grace window.</param>
    /// <param name="State">How the art stands.</param>
    /// <param name="PlaceholderOpacity">
    /// How much of the placeholder is drawn over the texture: 1 while the art is not ready (and no previous cover stands in), falling to 0 over the hand-over after it
    /// arrives, and 0 for art that was ready the first time the area was drawn.
    /// </param>
    /// <param name="PreviousTexture">The previous ready texture of the same cover slot while crossfading into <paramref name="Texture"/>; null otherwise.</param>
    /// <param name="PreviousOpacity">Remaining opacity of <paramref name="PreviousTexture"/> during a cover crossfade (1 down to 0).</param>
    public readonly record struct ArtView(
        Texture2D? Texture,
        ArtState State,
        float PlaceholderOpacity,
        Texture2D? PreviousTexture = null,
        float PreviousOpacity = 0f);
}
