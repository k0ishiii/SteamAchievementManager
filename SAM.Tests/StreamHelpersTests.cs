using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// The primitive readers underneath the binary key-values parser. Everything they read comes
    /// from a file SAM does not write, so these pin two things: running out of input is always an
    /// <see cref="EndOfStreamException"/> (never a made-up value, never a debug-build crash), and
    /// a long string costs linear time.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class StreamHelpersTests
    {
        private static MemoryStream Bytes(params byte[] data) => new(data, false);

        [Fact]
        public void FixedSizeValuesDecodeLittleEndian()
        {
            using var stream = Bytes(
                0x2A,
                0x78, 0x56, 0x34, 0x12,
                0xFE, 0xFF, 0xFF, 0xFF,
                0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01,
                0x00, 0x00, 0xC0, 0x3F);

            Assert.Equal(0x2A, stream.ReadValueU8());
            Assert.Equal(0x12345678u, stream.ReadValueU32());
            Assert.Equal(-2, stream.ReadValueS32());
            Assert.Equal(0x0102030405060708UL, stream.ReadValueU64());
            Assert.Equal(1.5f, stream.ReadValueF32());
            Assert.Equal(stream.Length, stream.Position);
        }

        [Fact]
        public void AByteReadAtTheEndOfTheStreamThrowsInsteadOfReturningFF()
        {
            // ReadByte reports the end as -1, which a plain cast turned into 0xFF: a byte the
            // parser could not tell apart from real data.
            using var stream = Bytes();

            Assert.Throws<EndOfStreamException>(() => stream.ReadValueU8());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public void AShortFourByteValueThrowsRatherThanCarryingOnWithAPartialRead(int available)
        {
            var data = new byte[available];

            Assert.Throws<EndOfStreamException>(() => Bytes(data).ReadValueS32());
            Assert.Throws<EndOfStreamException>(() => Bytes(data).ReadValueU32());
            Assert.Throws<EndOfStreamException>(() => Bytes(data).ReadValueF32());
        }

        [Fact]
        public void AShortEightByteValueThrows()
        {
            Assert.Throws<EndOfStreamException>(() => Bytes(1, 2, 3, 4, 5, 6, 7).ReadValueU64());
        }

        [Fact]
        public void AStringStopsAtAndConsumesItsTerminator()
        {
            using var stream = Bytes((byte)'a', (byte)'b', 0, (byte)'c', 0);

            Assert.Equal("ab", stream.ReadStringUnicode());
            Assert.Equal(3, stream.Position);
            Assert.Equal("c", stream.ReadStringUnicode());
        }

        [Fact]
        public void AnImmediateTerminatorIsAnEmptyString()
        {
            using var stream = Bytes(0, 0x2A);

            Assert.Equal("", stream.ReadStringUnicode());
            Assert.Equal(1, stream.Position);
        }

        [Fact]
        public void MultiByteUtf8IsDecodedWhole()
        {
            var text = "Café – 漢字 \U0001F3C6";
            var encoded = Encoding.UTF8.GetBytes(text);
            var data = new byte[encoded.Length + 1];
            encoded.CopyTo(data, 0);

            Assert.Equal(text, Bytes(data).ReadStringUnicode());
        }

        [Fact]
        public void AnUnterminatedStringThrowsRatherThanEndingEarly()
        {
            Assert.Throws<EndOfStreamException>(() => Bytes((byte)'a', (byte)'b').ReadStringUnicode());
        }

        /// <summary>
        /// The buffer used to grow by a fixed 128 bytes, re-copying everything each time --
        /// quadratic in the string's length. Eight megabytes of unterminated text took that into
        /// the hundreds of gigabytes of copying; linear growth reads it in well under a second.
        /// The bound here is deliberately generous, so it only fails on the complexity class,
        /// never on a slow machine.
        /// </summary>
        [Fact]
        public void AVeryLongStringIsReadInLinearTime()
        {
            const int length = 8 * 1024 * 1024;
            var data = new byte[length + 1];
            data.AsSpan(0, length).Fill((byte)'x');

            var watch = Stopwatch.StartNew();
            var text = Bytes(data).ReadStringUnicode();
            watch.Stop();

            Assert.Equal(length, text.Length);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Reading took {watch.Elapsed}.");
        }

        [Fact]
        public void AWideTerminatorIsMatchedOnWholeCharactersOnly()
        {
            // UTF-16 'A' is 41 00: a zero byte, but not a zero character, so it must not end the
            // string.
            var data = new byte[] { 0x41, 0x00, 0x42, 0x00, 0x00, 0x00 };

            Assert.Equal("AB", Bytes(data).ReadStringInternalDynamic(Encoding.Unicode, '\0'));
        }
    }
}
