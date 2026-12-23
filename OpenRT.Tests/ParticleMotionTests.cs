using System.Numerics;
using NUnit.Framework;
using OpenRT.Gameplay;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ParticleMotionTests
    {
        [Test]
        public void AParticleIsInTheSamePlaceAfterShortAndLongSteps()
        {
            static (Vector2 Position, Vector2 Velocity) Fly(int stepsPerSecond)
            {
                var particle = (Position: new Vector2(500, 500), Velocity: new Vector2(250, -180));
                for (int i = 0; i < stepsPerSecond / 2; i++)
                    particle = ParticleMotion.Step(particle.Position, particle.Velocity, 1000.0 / stepsPerSecond);
                return particle;
            }

            var coarse = Fly(240);
            var fine = Fly(5000);

            Assert.That(fine.Position.X, Is.EqualTo(coarse.Position.X).Within(0.05f));
            Assert.That(fine.Position.Y, Is.EqualTo(coarse.Position.Y).Within(0.05f));
            Assert.That(fine.Velocity.Y, Is.EqualTo(coarse.Velocity.Y).Within(0.05f));
            // 0.98 of the sideways speed is kept over each millisecond, so it travels about 250 * 0.05 pixels and stops.
            Assert.That(fine.Position.X - 500, Is.EqualTo(250f / 20.2027f).Within(0.05f));
        }
    }
}
