using System;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    // The sign-in card in the place of the page, and the account's panel under the player card.
    public sealed partial class GetMapsView
    {
        private const float CardWidth = 560f;
        private const float AccountWidth = 330f, AccountRowHeight = 44f;

        // The middle of what the card takes the place of: the list and the column at its right.
        private const float CardCentre = (ContentLeft - 20f + SideLeft + SideWidth) / 2f;

        // Between the header and the key hints.
        private const float CardRoom = 972f;

        private readonly FormLines formLines = new();

        private void DrawSignIn(UiPainter p, GetMapsViewModel m, SignInCard card)
        {
            float left = MathF.Round(CardCentre - CardWidth / 2f);
            // The card's place follows from its height as a form without a message, a little above the middle. So no state
            // moves anything above what it adds or leaves out.
            var plain = new FormCard(p, formLines, left, 0f, CardWidth, draws: false);
            LayForm(ref plain, m, card, SignInStage.Form, SignInNotice.None);
            float top = MathF.Round(HeaderHeight + (CardRoom - plain.Height) * 0.42f);

            var measured = new FormCard(p, formLines, left, top, CardWidth, draws: false);
            Lay(ref measured, m, card);
            p.Panel(new RectangleF(left, top, CardWidth, measured.Height), raised: true);
            var form = new FormCard(p, formLines, left, top, CardWidth, draws: true);
            Lay(ref form, m, card);

            switch (card.Stage)
            {
                case SignInStage.Form:
                    string enter = card.Notice == SignInNotice.GameTooOld && m.Focus == GetMapsFocus.SignInSubmit
                        ? Texts.Common.OpenReleases() : Texts.Signin.Button();
                    CardHints(p, left, card.Locked ? null : enter, Texts.Common.LeaveScreen());
                    break;
                case SignInStage.Checking:
                    CardHints(p, left, null, Texts.Signin.Cancel());
                    break;
            }
        }

        private void Lay(ref FormCard form, GetMapsViewModel m, SignInCard card)
        {
            if (card.Stage == SignInStage.Done) form.Heading(FormIcon.Tick, Texts.Signin.DoneTitle(), card.DoneAs?.Value);
            else LayForm(ref form, m, card, card.Stage, card.Notice);
        }

        // The form and the check of what it sent have the same rows, so that nothing jumps between them.
        private void LayForm(ref FormCard form, GetMapsViewModel m, SignInCard card, SignInStage stage, SignInNotice notice)
        {
            bool checking = stage == SignInStage.Checking;
            bool open = !checking && !card.Locked;

            form.Heading(FormIcon.Person, Texts.Signin.Title(), card.Downloads?.Value ?? Texts.Signin.ForDownloads());
            form.Space(22f);
            Notice(ref form, card, notice);

            var row = form.Field(FormIcon.Person, Texts.Signin.NameField(), card.Name, null, false, null,
                m.Focus == GetMapsFocus.SignInName && open, open, out _);
            Part(form.Draws, GetMapsSignInPart.Name, row);
            form.Space(10f);
            row = form.Field(FormIcon.Lock, Texts.Signin.PasswordField(), "", card.Password, card.ShowPassword,
                card.ShowPassword ? Texts.Signin.HidePassword() : Texts.Signin.ShowPassword(),
                m.Focus == GetMapsFocus.SignInPassword && open, open, out var reveal);
            Part(form.Draws, GetMapsSignInPart.Password, row);
            // After its row, so that a press on it is not one on the field.
            Part(form.Draws, GetMapsSignInPart.Reveal, reveal);

            form.Space(18f);
            form.SwitchAndLink(Texts.Signin.Stay(), card.Stay && card.CanStay, card.CanStay && open, Texts.Signin.Forgot(), !checking,
                out var stay, out var forgot);
            Part(form.Draws, GetMapsSignInPart.Stay, stay);
            Part(form.Draws, GetMapsSignInPart.Forgot, forgot);

            form.Space(22f);
            var first = checking
                ? new FormButton(Texts.Signin.Cancel())
                : new FormButton(Texts.Signin.NoAccount(), Outside: true);
            var second = new FormButton(
                checking ? Texts.Signin.CheckingTitle() : notice switch
                {
                    SignInNotice.ServerAway => Texts.Signin.Retry(),
                    SignInNotice.GameTooOld => Texts.Common.OpenReleases(),
                    _ => Texts.Signin.Button()
                },
                Primary: !card.Locked, Enabled: !card.Locked, Outside: !checking && notice == SignInNotice.GameTooOld);
            form.Buttons(first, second, out var quiet, out var main);
            // While it checks, the quiet button is the one that gives the sign-in up.
            if (checking)
            {
                Part(form.Draws, GetMapsSignInPart.Submit, quiet);
            }
            else
            {
                Part(form.Draws, GetMapsSignInPart.Register, quiet);
                Part(form.Draws, GetMapsSignInPart.Submit, main);
            }

            form.Space(18f);
            form.Note(Texts.Signin.InviteNeeded());
        }

        private static void Notice(ref FormCard form, SignInCard card, SignInNotice notice)
        {
            switch (notice)
            {
                case SignInNotice.NameOrPassword:
                    form.Message(Texts.Signin.Wrong(), null, warning: true);
                    break;
                case SignInNotice.TooManyTries:
                    form.Message(Texts.Signin.TooMany(), card.Wait?.Value, warning: true);
                    break;
                case SignInNotice.Refused:
                    form.Message(Texts.Signin.Refused(), null, warning: true);
                    break;
                case SignInNotice.ServerAway:
                    form.Message(Texts.Signin.NoAnswer(), Texts.Signin.NoAnswerDetail(), warning: true);
                    break;
                case SignInNotice.GameTooOld:
                    form.Message(Texts.Common.GameTooOld(), Texts.Common.GameTooOldHint(), warning: true);
                    break;
                case SignInNotice.SignedOutByServer:
                    form.Message(Texts.Signin.SignedOut(), Texts.Signin.SignedOutDetail(), warning: false);
                    break;
                case SignInNotice.Suspended:
                    form.Message(Texts.Signin.Suspended(), null, warning: true);
                    break;
                case SignInNotice.Closing:
                    form.Message(Texts.Signin.Closing(), Texts.Signin.ClosingDetail(), warning: true);
                    break;
                case SignInNotice.NoKeyring:
                    form.Message(Texts.Signin.NoKeyring(), Texts.Signin.NoKeyringDetail(), warning: false);
                    break;
            }
        }

        // The walk that measures the card draws nothing to press.
        private void Part(bool drawn, GetMapsSignInPart part, RectangleF rect)
        {
            if (drawn) Add(GetMapsHitKind.SignIn, (int)part, rect);
        }

        private static void CardHints(UiPainter p, float x, string? enter, string escape)
        {
            float cy = Height - 29f;
            var colour = p.OnBackdropMuted;
            if (enter != null) x += p.KeyHint(x, cy, "Enter", enter, colour) + 24f;
            p.KeyHint(x, cy, "Esc", escape, colour);
        }

        // ---------------------------------------------------------------- the account's panel

        private void DrawAccount(UiPainter p, GetMapsViewModel m, AccountPanel account)
        {
            var c = p.Skin.Colours;
            float inner = account.Asking && !account.Busy
                ? 44f + 2f * AccountRowHeight
                : AccountRowHeight + 70f + (account.Busy ? 0f : 2f * AccountRowHeight);
            var box = new RectangleF(Width - 24f - AccountWidth, HeaderHeight + 6f, AccountWidth, inner + 20f);
            p.Panel(box, raised: true);
            Add(GetMapsHitKind.PanelArea, -1, box);

            float x = box.X + 10f, width = box.Width - 20f, y = box.Y + 10f;
            if (account.Asking && !account.Busy)
            {
                p.TextMiddle(p.Fit(Texts.Account.SignOutAllQuestion(), width - 24f, 16f, FontFace.Text, FontWeight.SemiBold), x + 12f, y + 20f,
                    16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                y += 44f;
                AccountRow(p, m, new RectangleF(x, y, width, AccountRowHeight - 4f), GetMapsAccountRow.ConfirmSignOut,
                    Texts.Account.SignOutAll());
                y += AccountRowHeight;
                AccountRow(p, m, new RectangleF(x, y, width, AccountRowHeight - 4f), GetMapsAccountRow.KeepSignedIn,
                    Texts.Account.KeepSignedIn());
                return;
            }

            AccountRow(p, m, new RectangleF(x, y, width, AccountRowHeight - 4f), GetMapsAccountRow.Profile, Texts.Account.LocalProfile());
            y += AccountRowHeight;
            p.Divider(x, y + 2f, width);
            p.PersonIcon(x + 24f, y + 35f, 26f, c.Text);
            if (account.Name is { } name)
            {
                p.TextMiddle(p.Fit(name, width - 60f, 18f, FontFace.Text, FontWeight.Bold, UiTextRole.RowLabel), x + 48f, y + 24f, 18f,
                    c.Text, FontFace.Text, FontWeight.Bold);
                string standing = account.StandingUnknown ? Texts.Account.StandingUnknown() : Texts.Account.SignedIn();
                p.TextMiddle(p.Fit(standing, width - 60f, 14f), x + 48f, y + 48f, 14f, c.Muted);
            }
            else
            {
                p.TextMiddle(p.Fit(Texts.Account.SignedIn(), width - 60f, 16f, FontFace.Text, FontWeight.SemiBold), x + 48f, y + 35f, 16f,
                    c.Text, FontFace.Text, FontWeight.SemiBold);
            }
            y += 70f;
            if (account.Busy) return;
            AccountRow(p, m, new RectangleF(x, y, width, AccountRowHeight - 4f), GetMapsAccountRow.SignOut, Texts.Account.SignOut());
            y += AccountRowHeight;
            AccountRow(p, m, new RectangleF(x, y, width, AccountRowHeight - 4f), GetMapsAccountRow.SignOutEverywhere,
                Texts.Account.SignOutAll());
        }

        private void AccountRow(UiPainter p, GetMapsViewModel m, RectangleF row, GetMapsAccountRow kind, string label)
        {
            var c = p.Skin.Colours;
            if (m.Hover is { } hover && row.Contains(hover)) p.Fill(row, c.AccentWash(c.Raised, 0.18f, c.Muted), 8f);
            p.TextMiddle(p.Fit(label, row.Width - 24f, 15f, FontFace.Text, FontWeight.SemiBold), row.X + 12f, row.Y + row.Height / 2f, 15f,
                c.Text, FontFace.Text, FontWeight.SemiBold);
            Add(GetMapsHitKind.AccountRow, (int)kind, row);
        }
    }
}
