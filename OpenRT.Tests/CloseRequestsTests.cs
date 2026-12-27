using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using OpenRT.Graphics;
using Veldrid.Sdl2;

namespace OpenRT.Tests
{
    /// <summary>Who asks the game to end, by the events SDL hands out.</summary>
    [TestFixture]
    public class CloseRequestsTests
    {
        // C is the close request of the window, M another event of the window, K a key, and Q a quit request. Expected are P for
        // the player, S for the system and a dash for neither.
        [TestCase("Q", "S")]
        [TestCase("CQ", "P-", Description = "the close button")]
        [TestCase("CQCQ", "P-P-", Description = "the close button twice")]
        [TestCase("CQQ", "P-S", Description = "the system, while the question of the close button may be open")]
        [TestCase("CQKQ", "P--S")]
        [TestCase("CKQ", "P-S", Description = "a close request that brought no quit request")]
        [TestCase("MQ", "-S")]
        public void AQuitRightBehindACloseRequestBelongsToIt(string events, string expected)
        {
            var requests = new CloseRequests();

            Assert.That(string.Concat(events.Select(e => "-PS"[(int)requests.Of(ref Make(e)[0])])), Is.EqualTo(expected));
        }

        private static SDL_Event[] Make(char kind)
        {
            var made = new SDL_Event[1];
            if (kind is 'C' or 'M')
                Unsafe.As<SDL_Event, SDL_WindowEvent>(ref made[0]) = new SDL_WindowEvent
                {
                    type = SDL_EventType.WindowEvent, @event = kind == 'C' ? SDL_WindowEventID.Close : SDL_WindowEventID.Moved
                };
            else
                made[0].type = kind == 'Q' ? SDL_EventType.Quit : SDL_EventType.KeyDown;
            return made;
        }
    }
}
