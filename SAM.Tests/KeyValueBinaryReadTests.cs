using System;
using System.IO;
using System.Text;
using SAM.Core.Steam;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Drives <see cref="KeyValue.ReadAsBinary(Stream)"/> directly against hand-built byte
    /// streams in the format it reads: one byte of <see cref="KeyValueType"/>, a null-terminated
    /// UTF-8 name, an optional value, and a terminating <see cref="KeyValueType.End"/> per level.
    /// </summary>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class KeyValueBinaryReadTests
    {
        private static void WriteName(Stream stream, string name)
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            stream.Write(bytes, 0, bytes.Length);
            stream.WriteByte(0);
        }

        /// <summary>
        /// <paramref name="levels"/> nested <see cref="KeyValueType.None"/> entries, an Int32
        /// leaf at the bottom, then one closing <see cref="KeyValueType.End"/> per level
        /// (including the root). A well-formed stream for exactly that many levels of nesting.
        /// </summary>
        private static byte[] BuildNested(int levels)
        {
            using MemoryStream stream = new();

            for (var i = 0; i < levels; i++)
            {
                stream.WriteByte((byte)KeyValueType.None);
                WriteName(stream, "level" + i);
            }

            stream.WriteByte((byte)KeyValueType.Int32);
            WriteName(stream, "leaf");
            stream.Write(BitConverter.GetBytes(1), 0, 4);

            for (var i = 0; i <= levels; i++)
            {
                stream.WriteByte((byte)KeyValueType.End);
            }

            return stream.ToArray();
        }

        /// <summary>Just the opening markers, with no leaf and no closings at all.</summary>
        private static byte[] BuildUnclosedNesting(int levels)
        {
            using MemoryStream stream = new();
            for (var i = 0; i < levels; i++)
            {
                stream.WriteByte((byte)KeyValueType.None);
                WriteName(stream, "level" + i);
            }
            return stream.ToArray();
        }

        [Fact]
        public void ReasonablyNestedDataParsesSuccessfully()
        {
            using MemoryStream stream = new(BuildNested(10), false);
            KeyValue root = new();

            Assert.True(root.ReadAsBinary(stream));

            var node = root;
            for (var i = 0; i < 10; i++)
            {
                Assert.NotNull(node.Children);
                node = Assert.Single(node.Children);
                Assert.Equal("level" + i, node.Name);
            }
        }

        [Fact]
        public void NestingWithinTheCapStillParsesSuccessfully()
        {
            // Comfortably past anything a real schema uses, but under the cap.
            using MemoryStream stream = new(BuildNested(100), false);
            KeyValue root = new();

            Assert.True(root.ReadAsBinary(stream));
        }

        [Fact]
        public void ExcessiveNestingFailsCleanlyInsteadOfOverflowingTheStack()
        {
            // Comfortably past the 128-level cap. Reaching this assertion at all is part of
            // what is being tested -- unbounded recursion here would never return.
            using MemoryStream stream = new(BuildUnclosedNesting(5000), false);
            KeyValue root = new();

            var result = root.ReadAsBinary(stream);

            Assert.False(result);
        }

        [Fact]
        public void TruncatedDataFailsCleanly()
        {
            var data = BuildNested(3);
            using MemoryStream stream = new(data[..(data.Length - 2)], false);
            KeyValue root = new();

            Assert.False(root.ReadAsBinary(stream));
        }

        /// <summary>
        /// Every possible truncation point, not just the tail. Cutting inside a four-byte value
        /// or inside a name used to trip a Debug.Assert -- which terminates a debug build's whole
        /// process -- and in a release build carried on with zero bytes standing in for data.
        /// </summary>
        [Fact]
        public void TruncationAtAnyByteFailsCleanly()
        {
            var data = BuildNested(2);

            for (var length = 0; length < data.Length; length++)
            {
                using MemoryStream stream = new(data[..length], false);
                KeyValue root = new();

                Assert.False(root.ReadAsBinary(stream), $"A stream cut to {length} of {data.Length} bytes parsed as valid.");
            }
        }

        [Fact]
        public void AnUnknownTypeByteFailsCleanly()
        {
            using MemoryStream stream = new(new byte[] { 0x42, (byte)'x', 0, (byte)KeyValueType.End }, false);
            KeyValue root = new();

            Assert.False(root.ReadAsBinary(stream));
        }

        [Fact]
        public void EveryValueTypeRoundTripsThroughTheReader()
        {
            using MemoryStream stream = new();
            stream.WriteByte((byte)KeyValueType.String);
            WriteName(stream, "s");
            WriteName(stream, "text");
            stream.WriteByte((byte)KeyValueType.Int32);
            WriteName(stream, "i");
            stream.Write(BitConverter.GetBytes(-7), 0, 4);
            stream.WriteByte((byte)KeyValueType.Float32);
            WriteName(stream, "f");
            stream.Write(BitConverter.GetBytes(2.25f), 0, 4);
            stream.WriteByte((byte)KeyValueType.UInt64);
            WriteName(stream, "u");
            stream.Write(BitConverter.GetBytes(76561197960287930UL), 0, 8);
            stream.WriteByte((byte)KeyValueType.Color);
            WriteName(stream, "c");
            stream.Write(BitConverter.GetBytes(0xFF00FF00u), 0, 4);
            stream.WriteByte((byte)KeyValueType.End);
            stream.Position = 0;

            KeyValue root = new();
            Assert.True(root.ReadAsBinary(stream));

            Assert.Equal("text", root["s"].AsString(null));
            Assert.Equal(-7, root["i"].AsInteger(0));
            Assert.Equal(2.25f, root["f"].AsFloat(0f));
            Assert.Equal(76561197960287930UL, (ulong)root["u"].Value);
            Assert.Equal(0xFF00FF00u, (uint)root["c"].Value);
        }

        [Fact]
        public void ARepeatedKeyResolvesToItsFirstOccurrence()
        {
            using MemoryStream stream = new();
            stream.WriteByte((byte)KeyValueType.Int32);
            WriteName(stream, "value");
            stream.Write(BitConverter.GetBytes(1), 0, 4);
            stream.WriteByte((byte)KeyValueType.Int32);
            WriteName(stream, "VALUE");
            stream.Write(BitConverter.GetBytes(2), 0, 4);
            stream.WriteByte((byte)KeyValueType.End);
            stream.Position = 0;

            KeyValue root = new();
            Assert.True(root.ReadAsBinary(stream));

            Assert.Equal(1, root["value"].AsInteger(0));
        }

        [Fact]
        public void AWideStringFailsCleanlyRatherThanBeingMisread()
        {
            using MemoryStream stream = new();
            stream.WriteByte((byte)KeyValueType.WideString);
            WriteName(stream, "w");
            stream.WriteByte((byte)KeyValueType.End);
            stream.Position = 0;

            Assert.False(new KeyValue().ReadAsBinary(stream));
        }
    }
}
