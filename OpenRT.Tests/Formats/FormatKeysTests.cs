using System;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Skinning;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class FormatKeysTests
    {
        private const string ExpectedRtmSequence = "qwertyuiopasdfghjkl;zxcvbnm,./1234567890 ";
        private const string ExpectedPlayfieldSequence = "QWERTYUIOPASDFGHJKL;ZXCVBNM,./1234567890";

        [Test]
        public void All41KeysRoundTripAcrossRtmRtrRtsAndPlayfield()
        {
            Assert.That(FormatKeys.KeyCount, Is.EqualTo(41));
            Assert.That(ExpectedRtmSequence.Length, Is.EqualTo(41));

            for (int key = 0; key < FormatKeys.KeyCount; key++)
            {
                Assert.That(FormatKeys.IsValidKey(key), Is.True);

                string rtm = FormatKeys.ToRtmKey(key);
                string rtr = FormatKeys.ToRtrKey(key);
                string rts = FormatKeys.ToRtsKey(key);
                string playfield = FormatKeys.ToPlayfieldKey(key);

                Assert.That(rtm, Is.EqualTo(ExpectedRtmSequence[key].ToString()));
                Assert.That(rtr, Is.EqualTo(rtm));
                Assert.That(rts, Is.EqualTo(key == 40 ? "space" : rtm));
                Assert.That(playfield, Is.EqualTo(key == 40 ? "SPACE" : ExpectedPlayfieldSequence[key].ToString()));

                Assert.That(FormatKeys.FromRhythmTyper(rtm), Is.EqualTo((byte)key));
                Assert.That(FormatKeys.FromRhythmTyper(rts), Is.EqualTo((byte)key));
                Assert.That(FormatKeys.FromPlayfield(playfield), Is.EqualTo((byte)key));
            }
        }

        [Test]
        public void First30KeysMatchKeyboardLayoutQwertyPositions()
        {
            for (int i = 0; i < KeyboardLayout.KeyCount; i++)
            {
                string chartKey = KeyboardLayout.ChartKeyAt(i / KeyboardLayout.ColumnCount, i % KeyboardLayout.ColumnCount);
                Assert.That(FormatKeys.ToRtmKey(i), Is.EqualTo(chartKey));
                Assert.That(FormatKeys.ToRtsKey(i), Is.EqualTo(chartKey));
                Assert.That(FormatKeys.ToPlayfieldKey(i), Is.EqualTo(chartKey.ToUpperInvariant()));
                Assert.That(FormatKeys.TryParse(chartKey.ToUpperInvariant(), out byte parsed), Is.True);
                Assert.That(parsed, Is.EqualTo((byte)i));
            }
        }

        [TestCase(" ", (byte)40)]
        [TestCase("space", (byte)40)]
        [TestCase("SPACE", (byte)40)]
        [TestCase("Space", (byte)40)]
        [TestCase("Q", (byte)0)]
        [TestCase("q", (byte)0)]
        [TestCase(";", (byte)19)]
        [TestCase("/", (byte)29)]
        [TestCase("1", (byte)30)]
        [TestCase("0", (byte)39)]
        public void AliasesAndCaseInsensitiveKeysResolveToExpectedNumbers(string raw, byte expected)
        {
            Assert.That(FormatKeys.TryFromRhythmTyper(raw, out byte rtKey), Is.True);
            Assert.That(rtKey, Is.EqualTo(expected));
            Assert.That(FormatKeys.TryFromPlayfield(raw, out byte pfKey), Is.True);
            Assert.That(pfKey, Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        [TestCase("enter")]
        [TestCase("tab")]
        [TestCase("shift")]
        [TestCase(" q")]
        [TestCase("q ")]
        [TestCase("41")]
        [TestCase("-1")]
        [TestCase("é")]
        [TestCase("\0")]
        public void UnsupportedKeyStringsAreRejected(string? invalid)
        {
            Assert.That(FormatKeys.TryParse(invalid, out _), Is.False);
            Assert.That(FormatKeys.TryFromRhythmTyper(invalid, out _), Is.False);
            Assert.That(FormatKeys.TryFromPlayfield(invalid, out _), Is.False);
            Assert.That(() => FormatKeys.FromRhythmTyper(invalid), Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_FORMAT_KEY_INVALID"));
            Assert.That(() => FormatKeys.FromPlayfield(invalid), Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_FORMAT_KEY_INVALID"));
        }

        [TestCase(-1)]
        [TestCase(41)]
        [TestCase(255)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void OutOfRangeKeyNumbersAreRejected(int keyNumber)
        {
            Assert.That(FormatKeys.IsValidKey(keyNumber), Is.False);
            Assert.That(() => FormatKeys.ToRtmKey(keyNumber), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
            Assert.That(() => FormatKeys.ToRtrKey(keyNumber), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
            Assert.That(() => FormatKeys.ToRtsKey(keyNumber), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
            Assert.That(() => FormatKeys.ToPlayfieldKey(keyNumber), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
        }
    }

    [TestFixture]
    public class GameVersionTests
    {
        [Test]
        public void CurrentVersionMatchesProjectVersionWithoutBuildMetadata()
        {
            Assert.That(GameVersion.Current, Is.EqualTo("0.1.0-alpha.0.dev"));
            Assert.That(GameVersion.Current, Does.Not.Contain("+"));
        }

        [TestCase("1.2.3+deadbeef", "1.2.3")]
        [TestCase("0.1.0", "0.1.0")]
        [TestCase("0.2.0-beta.1+deadbeef", "0.2.0-beta.1")]
        [TestCase(null, GameVersion.Fallback)]
        [TestCase("", GameVersion.Fallback)]
        [TestCase("   ", GameVersion.Fallback)]
        [TestCase("+deadbeef", GameVersion.Fallback)]
        public void StripBuildMetadataRemovesShaAndFallsBackToZeroZeroZero(string? raw, string expected)
        {
            Assert.That(GameVersion.StripBuildMetadata(raw), Is.EqualTo(expected));
        }

        [Test]
        public void FromAssemblyFallsBackWhenNull()
        {
            Assert.That(GameVersion.FromAssembly(null), Is.EqualTo(GameVersion.Fallback));
        }
    }
}
