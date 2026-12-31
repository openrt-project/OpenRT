using NUnit.Framework;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.MapDownloads;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Accounts
{
    [TestFixture]
    public class PlayerDisplayIdentityTests
    {
        [Test]
        public void SignedInWithBlankLocalProfileShowsAccountNameOnly()
        {
            var signedIn = new AccountState.SignedIn("  Nova  ");

            foreach (string? blank in new[] { null, "", "   " })
            {
                var id = PlayerDisplayIdentity.Resolve(signedIn, blank);
                var pill = SongSelectUserPill.Build(blank, KeymodeKey.Vsrg(4), 14.82, accountState: signedIn);
                var profile = ProfilePlayerIdentity.Build(signedIn, blank);

                Assert.Multiple(() =>
                {
                    Assert.That(id.PrimaryName, Is.EqualTo("Nova"));
                    Assert.That(id.LocalProfileName, Is.Null);
                    Assert.That(id.IsSignedIn, Is.True);
                    Assert.That(id.HeaderPillName, Is.EqualTo("Nova"));
                    Assert.That(pill.DisplayName, Is.EqualTo("Nova"));
                    Assert.That(pill.AvatarName, Is.EqualTo("Nova"));
                    Assert.That(pill.IsSignedIn, Is.True);
                    Assert.That(profile.EffectiveName, Is.EqualTo("Nova"));
                    Assert.That(profile.IsSignedIn, Is.True);
                    Assert.That(profile.DistinctLocalProfileName, Is.Null);
                });
            }
        }

        [Test]
        public void SignedInWithDistinctLocalProfileShowsAccountAndLocalSuffix()
        {
            var signedIn = new AccountState.SignedIn("Nova");
            var id = PlayerDisplayIdentity.Resolve(signedIn, "  Practice  ");
            var pill = SongSelectUserPill.Build("Practice", KeymodeKey.Vsrg(4), 14.82, accountState: signedIn);
            var profile = ProfilePlayerIdentity.Build(signedIn, "Practice");

            Assert.Multiple(() =>
            {
                Assert.That(id.PrimaryName, Is.EqualTo("Nova"));
                Assert.That(id.LocalProfileName, Is.EqualTo("Practice"));
                Assert.That(id.IsSignedIn, Is.True);
                Assert.That(id.HeaderPillName, Is.EqualTo("Nova · Practice"));
                Assert.That(pill.DisplayName, Is.EqualTo("Nova · Practice"));
                Assert.That(pill.AvatarName, Is.EqualTo("Nova"));
                Assert.That(pill.IsSignedIn, Is.True);
                Assert.That(profile.EffectiveName, Is.EqualTo("Nova"));
                Assert.That(profile.IsSignedIn, Is.True);
                Assert.That(profile.DistinctLocalProfileName, Is.EqualTo("Practice"));
            });
        }

        [Test]
        public void SignedInWithCaseInsensitiveMatchingLocalProfileDeduplicates()
        {
            var signedIn = new AccountState.SignedIn("Nova");
            var id = PlayerDisplayIdentity.Resolve(signedIn, "  nOvA ");
            var pill = SongSelectUserPill.Build("nova", KeymodeKey.Typing, null, accountState: signedIn);
            var profile = ProfilePlayerIdentity.Build(signedIn, "NOVA");

            Assert.Multiple(() =>
            {
                Assert.That(id.PrimaryName, Is.EqualTo("Nova"));
                Assert.That(id.LocalProfileName, Is.Null);
                Assert.That(id.IsSignedIn, Is.True);
                Assert.That(id.HeaderPillName, Is.EqualTo("Nova"));
                Assert.That(pill.DisplayName, Is.EqualTo("Nova"));
                Assert.That(pill.IsSignedIn, Is.True);
                Assert.That(profile.EffectiveName, Is.EqualTo("Nova"));
                Assert.That(profile.IsSignedIn, Is.True);
                Assert.That(profile.DistinctLocalProfileName, Is.Null);
            });
        }

        [Test]
        public void SignedOutWithBlankLocalProfileFallsBackToUnnamedPlayer()
        {
            var signedOut = new AccountState.SignedOut(SignOutCause.None);
            var id = PlayerDisplayIdentity.Resolve(signedOut, "   ");
            var pill = SongSelectUserPill.Build("", KeymodeKey.Typing, 12.4, accountState: signedOut);
            var profile = ProfilePlayerIdentity.Build(signedOut, null);

            Assert.Multiple(() =>
            {
                Assert.That(id.PrimaryName, Is.EqualTo(Texts.Common.PlayerUnnamed()));
                Assert.That(id.LocalProfileName, Is.Null);
                Assert.That(id.IsSignedIn, Is.False);
                Assert.That(id.HeaderPillName, Is.EqualTo(Texts.Common.PlayerUnnamed()));
                Assert.That(pill.DisplayName, Is.EqualTo(Texts.Common.PlayerUnnamed()));
                Assert.That(pill.IsSignedIn, Is.False);
                Assert.That(profile.EffectiveName, Is.EqualTo(Texts.Common.PlayerUnnamed()));
                Assert.That(profile.IsSignedIn, Is.False);
                Assert.That(profile.DistinctLocalProfileName, Is.Null);
            });
        }

        [Test]
        public void SignedOutWithCustomLocalProfileShowsLocalNameWithoutSignedInFlag()
        {
            AccountState?[] offlineStates =
            {
                null,
                new AccountState.SignedOut(SignOutCause.ByPlayer),
                new AccountState.SigningIn(),
                new AccountState.SigningOut(),
                new AccountState.Refused(SignInRefusal.NameOrPassword, null),
                new AccountState.ServerAway(MapFault.Offline, StillSignedIn: false),
                new AccountState.SignedIn("   ")
            };

            foreach (var state in offlineStates)
            {
                var id = PlayerDisplayIdentity.Resolve(state, "  Practice  ");
                var pill = SongSelectUserPill.Build("Practice", KeymodeKey.Vsrg(7), null, accountState: state);
                var profile = ProfilePlayerIdentity.Build(state, "Practice");

                Assert.Multiple(() =>
                {
                    Assert.That(id.PrimaryName, Is.EqualTo("Practice"));
                    Assert.That(id.LocalProfileName, Is.Null);
                    Assert.That(id.IsSignedIn, Is.False);
                    Assert.That(id.HeaderPillName, Is.EqualTo("Practice"));
                    Assert.That(pill.DisplayName, Is.EqualTo("Practice"));
                    Assert.That(pill.IsSignedIn, Is.False);
                    Assert.That(profile.EffectiveName, Is.EqualTo("Practice"));
                    Assert.That(profile.IsSignedIn, Is.False);
                    Assert.That(profile.DistinctLocalProfileName, Is.Null);
                });
            }
        }

        [Test]
        public void ResolveRecordedNamePrefersSignedInAccountOverLocalName()
        {
            Assert.Multiple(() =>
            {
                Assert.That(PlayerDisplayIdentity.ResolveRecordedName(new AccountState.SignedIn("Nova"), "Practice"), Is.EqualTo("Nova"));
                Assert.That(PlayerDisplayIdentity.ResolveRecordedName(new AccountState.SignedIn("Nova"), ""), Is.EqualTo("Nova"));
                Assert.That(PlayerDisplayIdentity.ResolveRecordedName(new AccountState.SignedOut(SignOutCause.ByPlayer), "Practice"), Is.EqualTo("Practice"));
                Assert.That(PlayerDisplayIdentity.ResolveRecordedName(null, "   "), Is.EqualTo(""));
            });
        }

        [Test]
        public void GetMapsPillStampChangesOnSignInSignOutAndLocalNameChanges()
        {
            var signedOut = new AccountState.SignedOut(SignOutCause.None);
            var signedInNova = new AccountState.SignedIn("Nova");
            var signedInMira = new AccountState.SignedIn("Mira");

            var stampOffline = Game.BuildGetMapsPillStamp(rating: null, signedOut, "Practice", 1);
            var stampOnline = Game.BuildGetMapsPillStamp(rating: null, signedInNova, "Practice", 1);
            var stampOtherAccount = Game.BuildGetMapsPillStamp(rating: null, signedInMira, "Practice", 1);
            var stampOtherLocal = Game.BuildGetMapsPillStamp(rating: null, signedInNova, "Alt", 1);
            var stampAvatarChanged = Game.BuildGetMapsPillStamp(rating: null, signedInNova, "Practice", 2);
            var stampSignedOutAgain = Game.BuildGetMapsPillStamp(rating: null, new AccountState.SignedOut(SignOutCause.ByPlayer), "Practice", 1);

            Assert.Multiple(() =>
            {
                Assert.That(stampOnline, Is.Not.EqualTo(stampOffline));
                Assert.That(stampOtherAccount, Is.Not.EqualTo(stampOnline));
                Assert.That(stampOtherLocal, Is.Not.EqualTo(stampOnline));
                Assert.That(stampAvatarChanged, Is.Not.EqualTo(stampOnline));
                Assert.That(stampSignedOutAgain, Is.EqualTo(stampOffline));
            });
        }
    }
}
