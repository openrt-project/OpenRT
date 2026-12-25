using NUnit.Framework;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>
    /// The name a skin's folder gets. The rules of Windows are decided by the code, so they are tested on every system.
    /// </summary>
    [TestFixture]
    public class SkinArchiveTests
    {
        [TestCase("")]
        [TestCase(" ")]
        [TestCase("   ")]
        public void ANameWithNothingInItNamesNoFolder(string name)
        {
            Assert.That(SkinArchive.CleanFolderName(name, windows: false), Is.Null);
            Assert.That(SkinArchive.CleanFolderName(name, windows: true), Is.Null);
        }

        [TestCase("My Skin", "My Skin", "My Skin")]
        [TestCase("Ünïcode スキン", "Ünïcode スキン", "Ünïcode スキン")]
        [TestCase(".hidden", ".hidden", ".hidden")]
        [TestCase("CONSOLE", "CONSOLE", "CONSOLE")]
        [TestCase("a/b", "a_b", "a_b")]
        [TestCase("a\0b", "a_b", "a_b")]
        [TestCase("a\\b", "a\\b", "a_b")]
        [TestCase("What?: <1>", "What?: <1>", "What__ _1_")]
        [TestCase("name. . ", "name. . ", "name")]
        [TestCase("CON", "CON", "_CON")]
        [TestCase("con.old", "con.old", "_con.old")]
        [TestCase("Lpt1 ", "Lpt1 ", "_Lpt1")]
        [TestCase("COM\u00B9", "COM\u00B9", "_COM\u00B9")]
        [TestCase("aux .x", "aux .x", "_aux .x")]
        public void AFolderNameIsKeptWhereTheSystemCanHaveIt(string name, string elsewhere, string onWindows)
        {
            Assert.That(SkinArchive.CleanFolderName(name, windows: false), Is.EqualTo(elsewhere));
            Assert.That(SkinArchive.CleanFolderName(name, windows: true), Is.EqualTo(onWindows));
        }

        [TestCase("C:other.png", true)]
        [TestCase("\\other.png", true)]
        [TestCase("/other.png", true)]
        [TestCase("other.png", false)]
        [TestCase("sub/other.png", false)]
        [TestCase("sub\\other.png", false)]
        [TestCase("1:other.png", false)]
        [TestCase("", false)]
        public void ARootedNameIsKnownFromItsText(string name, bool rooted)
        {
            Assert.That(SkinArchive.IsRooted(name), Is.EqualTo(rooted));
        }
    }
}
