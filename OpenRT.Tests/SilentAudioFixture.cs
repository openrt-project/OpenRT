using NUnit.Framework;
using OpenRT.Audio;

/// <summary>
/// Runs once before the first test of the assembly: every <see cref="AudioManager"/> a test creates opens BASS's "No sound"
/// device, so the suite plays nothing through the machine's speakers. The device keeps real-time timing, so the tests that
/// measure playback rates and positions still measure something. It sits outside any namespace, which is what makes NUnit run
/// it for the whole assembly.
/// </summary>
[SetUpFixture]
public class SilentAudioFixture
{
    [OneTimeSetUp]
    public void UseTheNoSoundDevice() => AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
}
