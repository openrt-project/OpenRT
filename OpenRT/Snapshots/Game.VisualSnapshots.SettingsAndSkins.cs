using System;
using System.IO;
using OpenRT.Configuration;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT
{
    public partial class Game
    {
        private void AddSettingsAndSidebarShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The game's own settings screen over the current song, in the states of the settings mock. The menu theme is a
            // setting the screen follows, so the mode is changed there and put back after the last shot. Nothing is applied
            // from the invented export: only its report is read, since applying would write a skin folder.
            AddSettingsShot(ctx, "light-gameplay", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay()));
            AddSettingsShot(ctx, "dark-gameplay", ThemeMode.Dark, () => settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay()));
            AddSettingsShot(ctx, "light-dropdown", ThemeMode.Light, () =>
            {
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.OpenDropdown(Texts.Settings.RingCurve(), 4);
            });
            AddSettingsShot(ctx, "light-search-judgment", ThemeMode.Light, () => settingsScreen.SetQuery("judgment"));
            AddSettingsShot(ctx, "light-note-coloring", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionNoteColours()));
            AddSettingsShot(ctx, "light-keyboard", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionTypingKeyboard()));
            AddSettingsShot(ctx, "light-audio", ThemeMode.Light, () => settingsScreen.SelectSection(Texts.Settings.SectionSound()));
            AddSettingsShot(ctx, "light-search-fade", ThemeMode.Light, () => settingsScreen.SetQuery("fade"));
            AddSettingsShot(ctx, "light-search-keyword", ThemeMode.Light, () => settingsScreen.SetQuery("transparent"));
            AddSettingsShot(ctx, "light-import-result", ThemeMode.Light, () => settingsScreen.ShowImportResult(ImportSummary.Of(RtSettingsImport.Parse(VisualSnapshotFixtures.SnapshotSettingsExport).Report)));
            AddSettingsShot(ctx, "light-import-not-an-export", ThemeMode.Light, () => settingsScreen.ShowImportResult(ImportSummary.NotAnExport()));

            // A number field's text is applied when the field is left, so each shot ends with a step that puts the field away
            // unapplied and puts back any setting the shot committed, so the next shot starts from the same values.
            int savedApproachTime = skinManager.ApproachTimeMs.Value;
            float savedOffsetY = skinManager.OffsetY.Value;
            void NumberShot(string name, ThemeMode mode, Action enter)
            {
                AddSettingsShot(ctx, $"{(mode == ThemeMode.Light ? "light" : "dark")}-number-{name}", mode, enter);
                ctx.Step(0, () =>
                {
                    if (settingsScreen.IsEditingNumber) settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
                    skinManager.ApproachTimeMs.Value = savedApproachTime;
                    skinManager.OffsetY.Value = savedOffsetY;
                });
            }
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                NumberShot("focused", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                });
                NumberShot("typing", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                    VisualSnapshotFixtures.TypeInto(settingsScreen, "25");
                });
                NumberShot("out-of-range", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                    VisualSnapshotFixtures.TypeInto(settingsScreen, "20000");
                });
                NumberShot("clamped", mode, () =>
                {
                    settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                    settingsScreen.EditNumber(Texts.Settings.NoteLeadTime());
                    VisualSnapshotFixtures.TypeInto(settingsScreen, "99999");
                    settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
                });
            }
            NumberShot("offset-typing", ThemeMode.Light, () =>
            {
                settingsScreen.SelectSection(Texts.Settings.SectionTypingKeyboard());
                settingsScreen.EditNumber(Texts.Settings.KeyboardPosition(), 1);
                VisualSnapshotFixtures.TypeInto(settingsScreen, "-12");
            });
            ctx.Step(0, () =>
            {
                CloseSettings();
                skinManager.ApproachTimeMs.Value = savedApproachTime;
                skinManager.OffsetY.Value = savedOffsetY;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } mode) gallery.Mode = mode;
                if (ctx.GalleryAccent is { } accent) gallery.Accent = accent;
            });

            // The settings sidebar over the song select, on its first section, in light and dark mode; then the Audio offset
            // field under Timing opened for typing, and a search. The focus ring shows only in the shots a keyboard user would be in.
            // Every shot's end puts back the setting, section, search and focus look it changed, so the next starts from the same state.
            AddSidebarShot(ctx, "light-song-select", ThemeMode.Light, false, () => settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook()));
            AddSidebarShot(ctx, "dark-song-select", ThemeMode.Dark, false, () => settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook()));
            AddSidebarShot(ctx, "light-number-field-focused", ThemeMode.Light, false, () =>
            {
                settingsSidebar.SelectSection(Texts.Settings.SectionTiming());
                skinManager.AudioOffset.Value = 25;
                settingsSidebar.EditNumber(Texts.Settings.MusicTimingShift());
            });
            AddSidebarShot(ctx, "light-search", ThemeMode.Light, true, () => settingsSidebar.SetQuery("offset"));
        }

        private void AddSkinEditorMainShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The game's own skin editor over an invented skin in a temporary folder, never a player's skin: the Custom skin is
            // made from the game's defaults and changed with the editor's own edits, then exported and imported through its own
            // buttons' code. The editor of the game is put back, and the folder removed, by the last step.
            string? editorRoot = null;
            SkinEditorScreen? editorShots = null;
            SkinEditorScreen EditorShots()
            {
                if (editorShots != null) return editorShots;
                editorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-editor-snapshot-" + Guid.NewGuid().ToString("N"));
                editorShots = VisualSnapshotFixtures.BuildSkinEditorSnapshot(editorRoot);
                return editorShots;
            }
            void EditorShot(string name, ThemeMode mode, Action<SkinEditorScreen> enter) => ctx.StillShot($"game-skin-editor-{name}", 1200, () =>
            {
                ctx.GalleryMode ??= gallery.Mode;
                ctx.GalleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                var editor = EditorShots();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                enter(editor);
            });
            // A picture is named by a word of its own, so its file keeps its name when the page's words change.
            foreach (var (shot, page) in new (string Shot, Func<string> Page)[]
            {
                ("key-settings", Texts.Skins.KeysPage), ("label-settings", Texts.Skins.LabelsPage), ("game-elements", Texts.Skins.NotesEffectsPage),
                ("extra-note-coloring", Texts.Skins.NoteColouringPage), ("per-key-colors", Texts.Skins.KeyColoursPage),
                ("judgments", Texts.Common.JudgmentsHeading), ("sounds", Texts.Skins.SoundsPage), ("hitsounds", Texts.Skins.HitsoundsPage)
            })
            {
                EditorShot($"light-{shot}", ThemeMode.Light, editor =>
                {
                    editor.SelectPage(page());
                    editor.SelectKey("q");
                });
            }
            EditorShot("dark-key-settings", ThemeMode.Dark, editor => editor.SelectPage(Texts.Skins.KeysPage()));
            EditorShot("light-per-key-colors-key-selected", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeyColoursPage());
                editor.SelectKey("f");
            });
            EditorShot("light-key-settings-typing", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.HandleKey(Key.Enter, ModifierKeys.None);
                foreach (char character in "#E8C") editor.HandleText(character);
            });
            EditorShot("light-key-settings-number-focused", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.EditNumber(Texts.Skins.BorderThickness());
            });
            ctx.Step(0, () =>
            {
                if (editorShots?.IsEditingNumber == true) editorShots.HandleKey(Key.Escape, ModifierKeys.None);
            });
            EditorShot("light-judgements-number-out-of-range", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Common.JudgmentsHeading());
                editor.EditNumber(editor.FocusedControl!);
                foreach (char character in "9") editor.HandleText(character);
            });
            ctx.Step(0, () =>
            {
                if (editorShots?.IsEditingNumber == true) editorShots.HandleKey(Key.Escape, ModifierKeys.None);
            });
            EditorShot("light-judgements-list-open", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Common.JudgmentsHeading());
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            EditorShot("light-exported", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.Export();
            });
            EditorShot("light-import-failed", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                string notASkin = Path.Combine(editorRoot!, "not-a-skin.rts");
                File.WriteAllText(notASkin, "this is not a skin archive");
                editor.Import(notASkin);
            });
            // The pages that carry settings from the Settings screen are the longest ones; a remark under a row must not push the last row out.
            EditorShot("light-key-settings-aliases", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.EditNumber(Texts.Settings.KeySize());
                editor.HandleText('9');
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            EditorShot("light-game-elements-aliases", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.NotesEffectsPage());
                editor.EditNumber(Texts.Settings.PressedKeyLight());
                foreach (char character in "999") editor.HandleText(character);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            // The settings screen's Skin section, whose Edit skin row opens the editor above.
            AddSettingsShot(ctx, "light-skin", ThemeMode.Light, () =>
            {
                skinEditorOpen = false;
                skinEditor = ctx.GameEditor;
                settingsScreen.SelectSection(Texts.Settings.SectionSkin());
            });
            ctx.Step(0, () =>
            {
                CloseSettings();
                skinEditor = ctx.GameEditor;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } mode) gallery.Mode = mode;
                if (ctx.GalleryAccent is { } accent) gallery.Accent = accent;
                editorShots?.Dispose();
                VisualSnapshotFixtures.TryDeleteTempDirectory(editorRoot);
            });
        }

        private void AddSkinSafetyShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The skin editor over an invented skin that colors its keys one by one, in a temporary folder: its Key settings page
            // with the rows that skin cannot use switched off, the confirmation the Key look button asks, and the list of
            // backups. The editor of the game is put back, and the folder removed, by the last step.
            string? safetyRoot = null;
            SkinEditorScreen? safetyShots = null;
            SkinEditorScreen SafetyEditor()
            {
                if (safetyShots != null) return safetyShots;
                safetyRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-safety-snapshot-" + Guid.NewGuid().ToString("N"));
                safetyShots = VisualSnapshotFixtures.BuildSkinSafetySnapshot(safetyRoot);
                return safetyShots;
            }
            void SafetyShot(string name, Action<SkinEditorScreen> enter) => ctx.StillShot($"game-skin-safety-{name}", 1200, () =>
            {
                ctx.GalleryMode ??= gallery.Mode;
                ctx.GalleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = ThemeMode.Light;
                var editor = SafetyEditor();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                enter(editor);
            });
            SafetyShot("per-key-key-settings", editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                // Key color, Key opacity, Border color, Border thickness, Pressed key color, Pressed key opacity, then the Key look button.
                for (int row = 0; row < 6; row++) editor.HandleKey(Key.Down, ModifierKeys.None);
            });
            SafetyShot("switch-confirmation", editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.AskSwitchStyle();
            });
            SafetyShot("restore-list", editor =>
            {
                editor.SelectPage(Texts.Skins.KeysPage());
                editor.ShowBackups();
            });
            ctx.Step(0, () =>
            {
                CloseSettings();
                skinEditor = ctx.GameEditor;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } mode) gallery.Mode = mode;
                if (ctx.GalleryAccent is { } accent) gallery.Accent = accent;
                safetyShots?.Dispose();
                VisualSnapshotFixtures.TryDeleteTempDirectory(safetyRoot);
            });
        }

        private void AddSkinEditorTypingPageShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The skin editor's Typing page: every key unset (the rows show the theme), then with a few set.
            string? editorRoot = null;
            SkinEditorScreen? editorShots = null;
            SkinEditorScreen EditorShots()
            {
                if (editorShots != null) return editorShots;
                editorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-editor-snapshot-" + Guid.NewGuid().ToString("N"));
                editorShots = VisualSnapshotFixtures.BuildSkinEditorSnapshot(editorRoot);
                return editorShots;
            }
            void EditorShot(string name, ThemeMode mode, Action<SkinEditorScreen> enter) => ctx.StillShot($"game-skin-editor-{name}", 1200, () =>
            {
                ctx.GalleryMode ??= gallery.Mode;
                ctx.GalleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                var editor = EditorShots();
                OpenSettings();
                skinEditor = editor;
                skinEditorOpen = true;
                enter(editor);
            });
            EditorShot("light-typing-page", ThemeMode.Light, editor => editor.SelectPage(Texts.Skins.TypingPage()));
            EditorShot("light-typing-page-edited", ThemeMode.Light, editor =>
            {
                editor.SelectPage(Texts.Skins.TypingPage());
                editor.EditNumber(Texts.Skins.TypingTextSize());
                foreach (char character in "72") editor.HandleText(character);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
                editor.HandleKey(Key.Down, ModifierKeys.None);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
                foreach (char character in "#2B1B3F") editor.HandleText(character);
                editor.HandleKey(Key.Enter, ModifierKeys.None);
            });
            ctx.Step(0, () =>
            {
                CloseSettings();
                skinEditor = ctx.GameEditor;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } mode) gallery.Mode = mode;
                editorShots?.Dispose();
                VisualSnapshotFixtures.TryDeleteTempDirectory(editorRoot);
            });
        }

        private void AddBackgroundColourAndDimShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The background colour: its row on the settings page (light and dark), the two dim rows with it, and while its hex is
            // typed, its row in the sidebar, then gameplay over a chart with an image at five dim values. After the shots above, so
            // they keep their names and numbers; each group's last step puts the colour, the dim and the screens back.
            const string shotBackgroundColour = "#1A1A2E";
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                AddSettingsShot(ctx, $"{(mode == ThemeMode.Light ? "light" : "dark")}-background-colour", mode, () =>
                {
                    skinManager.BackgroundColour.Value = shotBackgroundColour;
                    settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                    FocusSnapshotBackgroundColourRow(ctx, () => settingsScreen.FocusedRow, key => settingsScreen.HandleKey(key, ModifierKeys.None));
                });
            }
            // Both dim rows and the colour row together, with no focus ring.
            AddSettingsShot(ctx, "light-appearance-dims-and-colour", ThemeMode.Light, () =>
            {
                skinManager.BackgroundColour.Value = shotBackgroundColour;
                settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                focusVisibility.NotePointerPress();
            });
            AddSettingsShot(ctx, "light-background-colour-typing", ThemeMode.Light, () =>
            {
                skinManager.BackgroundColour.Value = shotBackgroundColour;
                settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                focusVisibility.NoteKey(Key.Down);
                settingsScreen.EditColour(ctx.BackgroundColourRow);
                VisualSnapshotFixtures.TypeInto(settingsScreen, "#2B1B3F");
            });
            ctx.Step(0, () =>
            {
                if (settingsScreen.IsEditingNumber) settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
                CloseSettings();
                RestoreSnapshotBackground(ctx);
                focusVisibility.NotePointerPress();
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (ctx.GalleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
            });
            AddSidebarShot(ctx, "light-background-colour", ThemeMode.Light, true, () =>
            {
                skinManager.BackgroundColour.Value = shotBackgroundColour;
                settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook());
                FocusSnapshotBackgroundColourRow(ctx, () => settingsSidebar.FocusedRow, key => settingsSidebar.HandleKey(key, ModifierKeys.None));
            });
            ctx.Step(0, () => RestoreSnapshotBackground(ctx));
            // Archive sets leave BackgroundFilePath null until StartGameplay unpacks media (thumbnail extraction runs asynchronously).
            var (backgroundSet, backgroundDiff) = FirstChart(d =>
                VisualSnapshotFixtures.FirstNoteMs(d) <= 8000
                && (d.BackgroundFilePath ?? d.BackgroundEntryName ?? d.ParentSet?.BackgroundFilePath ?? d.ParentSet?.BackgroundEntryName) != null);
            if (backgroundSet != null && backgroundDiff != null)
            {
                ctx.Step(400, () =>
                {
                    ResetSnapshotFocusScene(ctx);
                    skinManager.BackgroundColour.Value = shotBackgroundColour;
                    if (!modManager.IsModActive("autoplay")) modManager.ToggleMod("autoplay");
                    StartGameplay(backgroundSet, backgroundDiff);
                    leadIn?.StartAt(VisualSnapshotFixtures.FirstNoteMs(backgroundDiff) - 200);
                });
                foreach (int dim in new[] { 0, 25, 50, 75, 100 })
                    ctx.Shot($"gameplay-background-dim-{dim}", 700, () => skinManager.BackgroundDim.Value = dim);
                ctx.Step(300, () =>
                {
                    if (currentScreen is ScreenState.Gameplay or ScreenState.Results) ReturnToSongSelect();
                    if (modManager.IsModActive("autoplay") != ctx.AutoplayWasOn) modManager.ToggleMod("autoplay");
                    RestoreSnapshotBackground(ctx);
                });
            }
        }

        private void AddColourPickerShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // The colour picker over the settings page, the sidebar and the skin editor, last so the shots above keep their names and
            // numbers. Each shot opens its picker in its own step, after a step that drew the screen: a picker is placed by the
            // control the last frame drew. Each group ends by putting the colour, the mode, the theme and the screens back.
            const string pickerColour = "#FF6A3D";
            var savedPickerMode = skinManager.ColourPickerMode.Value;
            string? pickerEditorRoot = null;
            SkinEditorScreen? pickerEditor = null;
            void PickerScene(ThemeMode mode)
            {
                ctx.GalleryMode ??= gallery.Mode;
                ctx.GalleryAccent ??= gallery.Accent;
                gallery.IsOpen = false;
                gallery.SkinName = UiSkinLoader.DefaultName;
                gallery.Accent = AccentSource.Preset;
                skinManager.InterfaceMode.Value = mode;
                skinManager.BackgroundColour.Value = "#000000";
                notificationOverlay.DismissAll();
                focusVisibility.NotePointerPress();
            }
            void PickerPage(ThemeMode mode, bool keyboard)
            {
                PickerScene(mode);
                OpenSettings();
                settingsScreen.SelectSection(Texts.Settings.SectionMenuLook());
                if (keyboard) FocusSnapshotBackgroundColourRow(ctx, () => settingsScreen.FocusedRow, key => settingsScreen.HandleKey(key, ModifierKeys.None));
            }
            void PickerEnd()
            {
                settingsScreen.CloseColourPicker();
                settingsSidebar.CloseColourPicker();
                pickerEditor?.CloseColourPicker();
                notificationOverlay.DismissAll();
                captureToasts = false;
                CloseSettings();
                CloseSettingsSidebar();
                skinEditor = ctx.GameEditor;
                skinEditorOpen = false;
                RestoreSnapshotBackground(ctx);
                skinManager.ColourPickerMode.Value = savedPickerMode;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                focusVisibility.NotePointerPress();
                if (ctx.GalleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (ctx.GalleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
            }
            static void TypeHex(Action<char> type)
            {
                foreach (char character in "808080") type(character);
            }

            void PickerPageShot(string name, ThemeMode mode, bool keyboard, Action enter)
            {
                ctx.Step(500, () => PickerPage(mode, keyboard));
                ctx.StillShot(name, 1200, enter);
                ctx.Step(0, PickerEnd);
            }
            // Opens the page's picker on black and takes it to the picker colour by typing its hex, so the old half of the swatch pair
            // shows black; Tab then ends the typing and the pointer rests on the square's handle.
            void PickBlackToOrange()
            {
                settingsScreen.OpenColourPicker(ctx.BackgroundColourRow, editHex: true);
                foreach (char character in pickerColour) settingsScreen.HandleText(character);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                settingsScreen.PointerMoved(VisualSnapshotFixtures.ColourPickerHandle(settingsScreen.ColourPickerLook!), NowMs());
            }
            PickerPageShot("colour-picker-settings", ThemeMode.Light, false, PickBlackToOrange);
            PickerPageShot("colour-picker-mode-list", ThemeMode.Light, false, () =>
            {
                skinManager.BackgroundColour.Value = pickerColour;
                settingsScreen.OpenColourPicker(ctx.BackgroundColourRow, editHex: true);
                // Hex has the focus: Tab goes to the mode dropdown, Enter opens its list, and two Downs reach HSB.
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Down, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Down, ModifierKeys.None);
            });
            PickerPageShot("colour-picker-keyboard-limit", ThemeMode.Light, true, () =>
            {
                // As a keyboard player: Enter opens it, Tab goes on to the mode and the first channel, 300 is more than a channel holds,
                // and Tab commits it with the limit's remark and moves to the next channel, which carries the focus ring.
                skinManager.BackgroundColour.Value = pickerColour;
                settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
                foreach (char character in "300") settingsScreen.HandleText(character);
                settingsScreen.HandleKey(Key.Tab, ModifierKeys.None);
            });
            PickerPageShot("colour-picker-gray-hue", ThemeMode.Light, false, () =>
            {
                skinManager.BackgroundColour.Value = pickerColour;
                skinManager.ColourPickerMode.Value = ColourPickerMode.Hsb;
                settingsScreen.OpenColourPicker(ctx.BackgroundColourRow, editHex: true);
                TypeHex(settingsScreen.HandleText);
            });
            PickerPageShot("colour-picker-dark", ThemeMode.Dark, false, PickBlackToOrange);

            // The skin editor's low Typing row: the picker opens to the left of it and keeps above the hint strip.
            ctx.Step(500, () =>
            {
                PickerScene(ThemeMode.Light);
                pickerEditorRoot = Path.Combine(Path.GetTempPath(), "openrt-skin-picker-snapshot-" + Guid.NewGuid().ToString("N"));
                pickerEditor = VisualSnapshotFixtures.BuildSkinEditorSnapshot(pickerEditorRoot);
                OpenSettings();
                skinEditor = pickerEditor;
                skinEditorOpen = true;
                pickerEditor.SelectPage(Texts.Skins.TypingPage());
            });
            ctx.StillShot("colour-picker-editor", 1200, () =>
            {
                pickerEditor!.OpenColourPicker(Texts.Skins.TimebarTrackColour());
                pickerEditor.PointerMoved(VisualSnapshotFixtures.ColourPickerHandle(pickerEditor.ColourPickerLook!));
            });
            ctx.Step(0, () =>
            {
                PickerEnd();
                pickerEditor?.Dispose();
                pickerEditor = null;
                VisualSnapshotFixtures.TryDeleteTempDirectory(pickerEditorRoot);
            });

            // The sidebar: the picker opens to the right of its row, over the song select.
            ctx.Step(500, () =>
            {
                PickerScene(ThemeMode.Light);
                CloseSettings();
                songSelectScreen.SetFocus(SongSelectFocus.List);
                OpenSettingsSidebar();
                settingsSidebar.SelectSection(Texts.Settings.SectionMenuLook());
            });
            ctx.StillShot("colour-picker-sidebar", 1200, () =>
            {
                settingsSidebar.OpenColourPicker(ctx.BackgroundColourRow, editHex: true);
                foreach (char character in pickerColour) settingsSidebar.HandleText(character);
                settingsSidebar.HandleKey(Key.Tab, ModifierKeys.None);
                settingsSidebar.PointerMoved(VisualSnapshotFixtures.ColourPickerHandle(settingsSidebar.ColourPickerLook!), NowMs());
            });
            ctx.Step(0, PickerEnd);

            // The undo toast after a kept change on the page: black to the picker colour, typed into the picker's hex field.
            ctx.Step(500, () =>
            {
                PickerPage(ThemeMode.Light, keyboard: false);
                skinManager.BackgroundColour.Value = "#000000";
            });
            ctx.Shot("colour-picker-undo-toast", 900, () =>
            {
                captureToasts = true;
                settingsScreen.OpenColourPicker(ctx.BackgroundColourRow, editHex: true);
                foreach (char character in pickerColour) settingsScreen.HandleText(character);
                settingsScreen.HandleKey(Key.Enter, ModifierKeys.None);
            });
            ctx.Step(0, PickerEnd);
        }

        private void AddStoryboardAndPlayerNameShots(VisualSnapshotContext ctx)
        {
            var gallery = ctx.Gallery;

            // Storyboard visuals and Player name rows at the bottom of Gameplay on the full page and in the sidebar.
            bool savedStoryboardVisuals = skinManager.StoryboardVisuals.Value;
            string savedPlayerName = skinManager.PlayerName.Value;
            AddSettingsShot(ctx, "light-formats-default", ThemeMode.Light, () =>
            {
                skinManager.StoryboardVisuals.Value = true;
                skinManager.PlayerName.Value = "";
                focusVisibility.NotePointerPress();
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.EditText(Texts.Settings.PlayerName());
                settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
            });
            AddSettingsShot(ctx, "light-player-name-editing", ThemeMode.Light, () =>
            {
                skinManager.StoryboardVisuals.Value = false;
                skinManager.PlayerName.Value = "";
                focusVisibility.NoteKey(Key.Enter);
                settingsScreen.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsScreen.EditText(Texts.Settings.PlayerName());
                VisualSnapshotFixtures.TypeInto(settingsScreen, "Mira");
            });
            ctx.Step(0, () =>
            {
                if (settingsScreen.IsEditingText) settingsScreen.HandleKey(Key.Escape, ModifierKeys.None);
                CloseSettings();
                focusVisibility.NotePointerPress();
                skinManager.StoryboardVisuals.Value = savedStoryboardVisuals;
                skinManager.PlayerName.Value = savedPlayerName;
                skinManager.InterfaceMode.Value = ctx.SavedMode;
                if (ctx.GalleryMode is { } restoredMode) gallery.Mode = restoredMode;
                if (ctx.GalleryAccent is { } restoredAccent) gallery.Accent = restoredAccent;
            });
            AddSidebarShot(ctx, "dark-formats", ThemeMode.Dark, false, () =>
            {
                skinManager.StoryboardVisuals.Value = true;
                skinManager.PlayerName.Value = "Mira";
                settingsSidebar.SelectSection(Texts.Settings.SectionDuringPlay());
                settingsSidebar.EditText(Texts.Settings.PlayerName());
                settingsSidebar.HandleKey(Key.Escape, ModifierKeys.None);
            });
            ctx.Step(0, () =>
            {
                skinManager.StoryboardVisuals.Value = savedStoryboardVisuals;
                skinManager.PlayerName.Value = savedPlayerName;
            });
        }
    }
}
