using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// ManagedBass's overloads that take an audio file as a <c>byte[]</c> pin it and unpin it from a free callback of the
    /// stream, which a garbage collection can take before BASS calls it. The game pins the bytes itself and passes the pointer.
    /// </summary>
    [TestFixture]
    public class ManagedBassOverloadTests
    {
        [Test]
        public void TheGameNeverHandsManagedBassAnAudioFileAsBytes()
        {
            Assert.That(Scan(typeof(KeySoundBank).Assembly), Is.Empty,
                "Pin the bytes with GCPin until the stream is freed, and call the overload that takes a pointer.");
        }

        [Test]
        public void TheScanFindsACallThatDoes()
        {
            Assert.That(Scan(typeof(ManagedBassOverloadTests).Assembly), Is.EqualTo(new[] { nameof(Bass.CreateStream) }));
        }

        // The reference the second test looks for. Nothing calls it.
        internal static int OpensBytes() => Bass.CreateStream(Array.Empty<byte>(), 0, 0, BassFlags.Default);

        /// <summary>The names of the methods of <see cref="Bass"/> with a <c>byte[]</c> file that <paramref name="assembly"/> calls.</summary>
        private static List<string> Scan(Assembly assembly)
        {
            var found = new List<string>();
            using var image = new PEReader(File.OpenRead(assembly.Location));
            MetadataReader metadata = image.GetMetadataReader();
            foreach (var handle in metadata.MemberReferences)
            {
                var member = metadata.GetMemberReference(handle);
                if (member.Parent.Kind != HandleKind.TypeReference) continue;
                var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
                if (metadata.GetString(type.Namespace) != nameof(ManagedBass) || metadata.GetString(type.Name) != nameof(Bass)) continue;

                // These three are the ones that register such a callback; each takes the file as its first argument.
                string name = metadata.GetString(member.Name);
                if (name is not (nameof(Bass.CreateStream) or nameof(Bass.SampleLoad) or nameof(Bass.MusicLoad))) continue;

                BlobReader signature = metadata.GetBlobReader(member.Signature);
                signature.ReadSignatureHeader();
                signature.ReadCompressedInteger();
                signature.ReadSignatureTypeCode();
                if (signature.ReadSignatureTypeCode() == SignatureTypeCode.SZArray && signature.ReadSignatureTypeCode() == SignatureTypeCode.Byte)
                    found.Add(name);
            }
            return found;
        }
    }
}
