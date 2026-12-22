using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Input;
using Veldrid;
using Veldrid.Sdl2;

namespace OpenRT.Tests
{
    [TestFixture]
    public class AudioVolumeLevelsTests
    {
        private AudioManager audio = null!;
        private AudioVolumeLevels levels = null!;

        [SetUp]
        public void SetUp()
        {
            audio = new AudioManager();
            levels = new AudioVolumeLevels(audio);
        }

        [TearDown]
        public void TearDown() => audio.Dispose();

        [Test]
        public void EachMeterIsItsOwnAudioSetting()
        {
            levels.Set(VolumeMeter.Master, 10);
            levels.Set(VolumeMeter.Music, 20);
            levels.Set(VolumeMeter.Hitsounds, 30);
            levels.Set(VolumeMeter.Buttons, 40);

            Assert.That(audio.MasterVolume.Value, Is.EqualTo(10.0));
            Assert.That(audio.MusicVolume.Value, Is.EqualTo(20.0));
            Assert.That(audio.HitsoundVolume.Value, Is.EqualTo(30.0));
            Assert.That(audio.ButtonVolume.Value, Is.EqualTo(40.0));
        }

        [Test]
        public void ALevelSetElsewhereIsReadAsTheNearestWholePercent()
        {
            audio.MusicVolume.Value = 40.6;

            Assert.That(levels.Get(VolumeMeter.Music), Is.EqualTo(41));
        }

        [Test]
        public void TheMuteIsTheAudioManagersMute()
        {
            levels.Muted = true;
            Assert.That(audio.Muted.Value, Is.True);
            Assert.That(audio.GetEffectiveMusicVolume(), Is.EqualTo(0f));

            audio.Muted.Value = false;
            Assert.That(levels.Muted, Is.False);
        }

        [Test]
        public void ASettingTheSettingsStoreSavesIsChangedByTheControl()
        {
            int changes = 0;
            audio.MasterVolume.ValueChanged += _ => changes++;

            levels.Set(VolumeMeter.Master, 77);

            Assert.That(changes, Is.EqualTo(1));
        }

        [TestCase(SDL_Keymod.None, ModifierKeys.None)]
        [TestCase(SDL_Keymod.LeftAlt, ModifierKeys.Alt)]
        [TestCase(SDL_Keymod.RightAlt, ModifierKeys.Alt)]
        [TestCase(SDL_Keymod.LeftShift, ModifierKeys.Shift)]
        [TestCase(SDL_Keymod.RightControl, ModifierKeys.Control)]
        [TestCase(SDL_Keymod.LeftAlt | SDL_Keymod.LeftControl, ModifierKeys.Alt | ModifierKeys.Control)]
        public void TheWindowSystemsModifierFlagsMapToTheOnesKeyEventsCarry(SDL_Keymod state, ModifierKeys expected)
        {
            Assert.That(WindowModifiers.Map(state), Is.EqualTo(expected));
        }
    }
}
