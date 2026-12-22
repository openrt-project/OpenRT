using System;
using System.IO;
using System.Linq;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Preview
{
    /// <summary>
    /// The skin editor mock's states, so every state can be reviewed in the gallery. The first four are the editor's
    /// lifecycle on its first page; the others show one page each while editing.
    /// </summary>
    public enum SkinEditorState
    {
        /// <summary>Editing the Key settings page.</summary>
        Editing,

        /// <summary>A skin file is being read; the Key settings page shows placeholders.</summary>
        Importing,

        /// <summary>The chosen file could not be read.</summary>
        ImportFailed,

        /// <summary>The skin was written to an .rts file.</summary>
        Exported,

        /// <summary>Editing the Label settings page.</summary>
        EditingLabels,

        /// <summary>Editing the Game elements page.</summary>
        EditingGameElements,

        /// <summary>Editing the Extra note coloring page.</summary>
        EditingExtraNotes,

        /// <summary>Editing the Per-key colours page.</summary>
        EditingKeyColours,

        /// <summary>Editing the Judgements page.</summary>
        EditingJudgements,

        /// <summary>Editing the Sounds page.</summary>
        EditingSounds,

        /// <summary>Editing the Hitsounds page.</summary>
        EditingHitsounds
    }

    /// <summary>VSRG skin editor states for gallery previews (kept separate from <see cref="SkinEditorState"/> to preserve Typing gallery slot counts).</summary>
    public enum VsrgSkinEditorState
    {
        /// <summary>Editing the VSRG Playfield &amp; scroll page.</summary>
        Playfield,

        /// <summary>Editing the VSRG Lane &amp; scratch colors page.</summary>
        Lanes,

        /// <summary>Editing the VSRG Notes &amp; receptors page.</summary>
        Notes
    }

    /// <summary>
    /// Non-production, draw-only mock of the skin editor for the gallery: the editor's own frame
    /// (<see cref="SkinEditorView"/>, drawn from <see cref="KitControls"/>) with the values of a skin read from a folder, or
    /// Rhythm Typer's custom-skin defaults where it sets none, and one state at a time. Nothing here changes or writes a skin.
    /// </summary>
    public static class PreviewSkinEditor
    {
        private static (EditorPage Page, EditorNotice Notice) SceneOf(SkinEditorState state) => state switch
        {
            SkinEditorState.Importing => (EditorPage.KeySettings, EditorNotice.Importing),
            SkinEditorState.ImportFailed => (EditorPage.KeySettings, EditorNotice.ImportFailed),
            SkinEditorState.Exported => (EditorPage.KeySettings, EditorNotice.Exported),
            SkinEditorState.EditingLabels => (EditorPage.LabelSettings, EditorNotice.None),
            SkinEditorState.EditingGameElements => (EditorPage.GameElements, EditorNotice.None),
            SkinEditorState.EditingExtraNotes => (EditorPage.ExtraNoteColoring, EditorNotice.None),
            SkinEditorState.EditingKeyColours => (EditorPage.KeyColours, EditorNotice.None),
            SkinEditorState.EditingJudgements => (EditorPage.Judgements, EditorNotice.None),
            SkinEditorState.EditingSounds => (EditorPage.Sounds, EditorNotice.None),
            SkinEditorState.EditingHitsounds => (EditorPage.Hitsounds, EditorNotice.None),
            _ => (EditorPage.KeySettings, EditorNotice.None)
        };

        private static EditorPage PageOf(VsrgSkinEditorState state) => state switch
        {
            VsrgSkinEditorState.Lanes => EditorPage.VsrgLanes,
            VsrgSkinEditorState.Notes => EditorPage.VsrgNotes,
            _ => EditorPage.VsrgPlayfield
        };

        /// <summary>
        /// Draws the Typing skin editor mock in <paramref name="state"/> over <paramref name="song"/>'s themed backdrop, with the values
        /// of <paramref name="rtSkin"/> (the game's defaults when null) read from <paramref name="folder"/>. The rows that offer
        /// a player setting a second time show <paramref name="player"/>'s values.
        /// </summary>
        public static void Draw(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart song, SkinData? rtSkin, string? folder, SkinManager player, SkinEditorState state, UiImageCache? images, float width, float height)
        {
            var (page, notice) = SceneOf(state);
            DrawCore(renderer, skinFor, song, rtSkin, folder, player, page, notice, images, width, height);
        }

        /// <summary>Draws the VSRG skin editor mock in <paramref name="state"/> over <paramref name="song"/>'s themed backdrop.</summary>
        public static void DrawVsrg(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart song, SkinData? rtSkin, string? folder, SkinManager player, VsrgSkinEditorState state, UiImageCache? images, float width, float height)
        {
            DrawCore(renderer, skinFor, song, rtSkin, folder, player, PageOf(state), EditorNotice.None, images, width, height);
        }

        private static void DrawCore(VeldridRenderer renderer, Func<PreviewChart, UiSkin> skinFor, PreviewChart song, SkinData? rtSkin, string? folder, SkinManager player, EditorPage page, EditorNotice notice, UiImageCache? images, float width, float height)
        {
            var p = new UiPainter(renderer, skinFor(song), images);
            bool vsrgPage = SkinEditorView.IsVsrgPage(page);
            string ext = vsrgPage ? SkinFile.OrtsExtension : SkinFile.ArchiveExtension;
            string fileName = folder != null ? Path.GetFileName(folder) + ext : "skin" + ext;

            // An in-memory session over the skin: the rows only read it, and it has no folder to write to. Without a skin the
            // mock shows the custom-skin defaults, which a skin made by the editor starts from.
            var shown = rtSkin;
            if (shown == null)
            {
                shown = new SkinData { Name = vsrgPage ? SkinManager.DefaultVsrgSkinName : "Default Skin" };
                CustomSkinDefaults.Apply(shown.Colors);
                if (vsrgPage) shown.Vsrg = VsrgSkinData.CreateDefault();
            }
            else if (vsrgPage && shown.Vsrg == null)
            {
                shown = new SkinData
                {
                    Name = shown.Name,
                    Author = shown.Author,
                    Version = shown.Version,
                    Description = shown.Description,
                    Colors = shown.Colors,
                    Keyboard = shown.Keyboard,
                    Visual = shown.Visual,
                    Vsrg = VsrgSkinData.CreateDefault()
                };
            }
            var session = new SkinEditSession(shown, null, player);
            var items = SkinEditorCatalog.Rows(page, session, player).Select(row => row.ToSetting()).Cast<Item>().ToList();
            string? focus = items.OfType<Setting>().FirstOrDefault() is { } first && page is not (EditorPage.KeyColours or EditorPage.Hitsounds or EditorPage.VsrgLanes) ? first.Label : null;
            string noticeText = notice switch
            {
                EditorNotice.Importing => fileName,
                EditorNotice.ImportFailed => SkinEditorView.ImportFailedMessage,
                EditorNotice.Exported => $"Exported {fileName}",
                _ => ""
            };

            var scene = new EditorScene(session, page, notice, noticeText, rtSkin?.Name ?? (vsrgPage ? SkinManager.DefaultVsrgSkinName : null), items, focus, null, -1, 0, 0f, VsrgMode: vsrgPage);
            SkinEditorView.Draw(p, scene, song.BackgroundPath, width, height, null);
        }
    }
}
