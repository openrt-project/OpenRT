using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Accounts;

namespace OpenRT.Tests.Accounts
{
    /// <summary>
    /// The system's own keyring, with an entry under an invented address that the test removes again. Windows is always tried.
    /// Elsewhere <c>OPENRT_TESTS_KEYRING=1</c> asks for it, because the keyring of a desktop can ask its owner to unlock it.
    /// </summary>
    [TestFixture]
    public class KeyringTests
    {
        private const string Asked = "OPENRT_TESTS_KEYRING";

        [Test]
        public void TheSystemsKeyringKeepsReplacesAndForgetsAToken()
        {
            if (!OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable(Asked) != "1")
                Assert.Ignore($"set {Asked}=1 to try this computer's keyring");
            var log = new List<string>();
            var keyring = TokenKeyring.ForThisSystem(log.Add);
            string server = $"https://keyring-{Guid.NewGuid():N}.example.test/";
            try
            {
                var before = keyring.Read(server);
                bool written = keyring.Write(server, "ortg_invented-one");
                // A Windows session that came over a network has no credential set (ERROR_NO_SUCH_LOGON_SESSION).
                if (!written && log.Any(line => line.Contains("error 1312"))) Assert.Ignore("this session has no Credential Manager");

                Assert.That(before, Is.EqualTo((true, (string?)null)), string.Join('\n', log));
                Assert.That(written, Is.True, string.Join('\n', log));
                Assert.That(keyring.Read(server).Token, Is.EqualTo("ortg_invented-one"));
                Assert.That(keyring.Write(server, "ortg_invented-two"), Is.True);
                Assert.That(keyring.Read(server).Token, Is.EqualTo("ortg_invented-two"));
            }
            finally
            {
                keyring.Delete(server);
            }
            Assert.That(keyring.Read(server), Is.EqualTo((true, (string?)null)));
            Assert.That(log, Is.Empty);
        }
    }
}
