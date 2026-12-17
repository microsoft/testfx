// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing;

// Bind to each assembly's embedded copy rather than compiling another copy into the test host.
public abstract class EmbeddedSerializerTestsBase
{
    private delegate bool ReadId(Stream stream, ushort id, int size, ref string? executionId, ref string? instanceId);

    protected abstract Assembly SerializerAssembly { get; }

    [TestMethod]
    public void WriteField_OmitsNullsAndFramesPresentValuesByByteSize()
    {
        using var stream = new MemoryStream();
        WritePair<int?>(123, 0x10203040);
        WritePair<long?>(456, 0x0102030405060708);
        WritePair<bool?>(7, false);
        WritePair<bool?>(8, true);
        WritePair<byte?>(9, 0xFE);
        WritePair<string?>(10, "\u03A9");
        WritePair<string?>(11, string.Empty);

        byte[] expected =
        [
            .. BitConverter.GetBytes((ushort)123), .. BitConverter.GetBytes(4), .. BitConverter.GetBytes(0x10203040),
            .. BitConverter.GetBytes((ushort)456), .. BitConverter.GetBytes(8), .. BitConverter.GetBytes(0x0102030405060708),
            .. BitConverter.GetBytes((ushort)7), .. BitConverter.GetBytes(1), 0,
            .. BitConverter.GetBytes((ushort)8), .. BitConverter.GetBytes(1), 1,
            .. BitConverter.GetBytes((ushort)9), .. BitConverter.GetBytes(1), 0xFE,
            .. BitConverter.GetBytes((ushort)10), .. BitConverter.GetBytes(2), 0xCE, 0xA9,
            .. BitConverter.GetBytes((ushort)11), .. BitConverter.GetBytes(0),
        ];
        Assert.AreSequenceEqual(expected, stream.ToArray());

        void WritePair<T>(ushort id, T value)
        {
            Action<Stream, ushort, T> write = Bind<Action<Stream, ushort, T>>("WriteField");
            write(stream, id, default!);
            write(stream, id, value);
        }
    }

    [TestMethod]
    public void WriteField_UntaggedValuesHaveNoFieldHeader()
    {
        using var stream = new MemoryStream();
        Action<Stream, byte?> writeByte = Bind<Action<Stream, byte?>>("WriteField");
        Action<Stream, string?> writeString = Bind<Action<Stream, string?>>("WriteField");
        writeByte(stream, null);
        writeString(stream, null);
        writeByte(stream, 42);
        writeString(stream, "A");

        byte[] expected = [42, .. BitConverter.GetBytes(1), 65];
        Assert.AreSequenceEqual(expected, stream.ToArray());
    }

    [TestMethod]
    public void WriteSize_EncodesBothSignedAndUnsignedShortWidths()
    {
        using var stream = new MemoryStream();
        Bind<Action<Stream>>("WriteSize", typeof(short))(stream);
        Bind<Action<Stream>>("WriteSize", typeof(ushort))(stream);
        byte[] expected = [.. BitConverter.GetBytes(2), .. BitConverter.GetBytes(2)];
        Assert.AreSequenceEqual(expected, stream.ToArray());
    }

    [TestMethod]
    public void WriteSize_UnsupportedValueTypeThrowsInvariantViolation()
    {
        Action<Stream> writeSize = Bind<Action<Stream>>("WriteSize", typeof(char));
        InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(() => writeSize(Stream.Null));

        Assert.StartsWith("This program location is thought to be unreachable.", exception.Message);
    }

    [TestMethod]
    public void IsNullOrEmpty_DistinguishesAbsentListsFromOneDefaultItem()
    {
        Func<byte[]?, bool> empty = Bind<Func<byte[]?, bool>>("IsNullOrEmpty", typeof(byte));
        Assert.IsTrue(empty(null));
        Assert.IsTrue(empty([]));
        Assert.IsFalse(empty([0]));
    }

    [TestMethod]
    public void ReadBool_UsesNonzeroAsTrueAndRejectsMissingBytes()
    {
        Func<Stream, bool> read = Bind<Func<Stream, bool>>("ReadBool");
        using var stream = new MemoryStream([0, 1, 255]);
        Assert.IsFalse(read(stream));
        Assert.IsTrue(read(stream));
        Assert.IsTrue(read(stream));
        Assert.ThrowsExactly<EndOfStreamException>(() => read(stream));
    }

    [TestMethod]
    [DataRow(0, 1, 0)]
    [DataRow(1, 1, 1)]
    [DataRow(2, 2, 4)]
    [DataRow(2, 2, 5)]
    [DataRow(1_000_000, 1, 1_000_000)]
    public void ReadCollectionLength_AcceptsValidBounds(int count, int itemSize, int remainingBytes)
    {
        using MemoryStream stream = CollectionPayload(count, remainingBytes);
        Func<Stream, int, int> read = Bind<Func<Stream, int, int>>("ReadCollectionLength");
        Assert.AreEqual(count, read(stream, itemSize));
        Assert.AreEqual(2L * sizeof(int), stream.Position, "Reading the count must not consume collection items.");
    }

    [TestMethod]
    [DataRow(-1, 1, 0)]
    [DataRow(1_000_001, 1, 1_000_001)]
    [DataRow(0, 0, 0)]
    [DataRow(0, -1, 0)]
    [DataRow(1, 1, 0)]
    [DataRow(2, 2, 3)]
    public void ReadCollectionLength_RejectsInvalidBounds(int count, int itemSize, int remainingBytes)
    {
        using MemoryStream stream = CollectionPayload(count, remainingBytes);
        Func<Stream, int, int> read = Bind<Func<Stream, int, int>>("ReadCollectionLength");
        Assert.AreEqual($"Collection length {count} is invalid for the remaining payload.", Assert.ThrowsExactly<InvalidDataException>(() => read(stream, itemSize)).Message);
        Assert.AreEqual(2L * sizeof(int), stream.Position);
    }

    [TestMethod]
    public void WriteListPayload_BackfillsSizeAndLeavesCursorAfterItems()
    {
        Action<Stream, ushort, byte[]?, Action<Stream, byte>> write = Bind<Action<Stream, ushort, byte[]?, Action<Stream, byte>>>("WriteListPayload", typeof(byte));
        using var stream = new MemoryStream();
        stream.WriteByte(99);
        write(stream, 1, null, WriteItem);
        write(stream, 2, [], WriteItem);
        write(stream, 3, [12, 34], WriteItem);
        stream.WriteByte(100);

        byte[] expected = [99, .. BitConverter.GetBytes((ushort)3), .. BitConverter.GetBytes(6), .. BitConverter.GetBytes(2), 12, 34, 100];
        Assert.AreSequenceEqual(expected, stream.ToArray());

        static void WriteItem(Stream output, byte value) => output.WriteByte(value);
    }

    [TestMethod]
    [DataRow(null, null, 2)]
    [DataRow("A", null, 3)]
    [DataRow(null, "B", 3)]
    [DataRow("A", "B", 4)]
    public void WriteExecutionScopedHeader_CountsOnlyPresentIds(string? execution, string? instance, int count)
    {
        using var stream = new MemoryStream();
        Bind<Action<Stream, string?, string?, ushort>>("WriteExecutionScopedHeader")(stream, execution, instance, 2);

        byte[] first = [.. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes(1), 65];
        byte[] second = [.. BitConverter.GetBytes((ushort)2), .. BitConverter.GetBytes(1), 66];
        byte[] expected =
        [
            .. BitConverter.GetBytes((ushort)count),
            .. execution is null ? [] : first,
            .. instance is null ? [] : second,
        ];
        Assert.AreSequenceEqual(expected, stream.ToArray());
    }

    [TestMethod]
    public void WriteExecutionScopedHeader_WritesInstanceIdWithoutExecutionId()
    {
        using var stream = new MemoryStream();
        Bind<Action<Stream, string?, string?, ushort>>("WriteExecutionScopedHeader")(stream, null, "B", 0);
        byte[] expected = [.. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes((ushort)2), .. BitConverter.GetBytes(1), 66];
        Assert.AreSequenceEqual(expected, stream.ToArray());
    }

    [TestMethod]
    public void TryReadExecutionScopedField_UpdatesOnlyMatchingIdAndLeavesUnknownPayloadUnread()
    {
        ReadId read = Bind<ReadId>("TryReadExecutionScopedField");
        using var stream = new MemoryStream([65, 66, 67]);
        string? execution = null;
        string? instance = null;
        Assert.IsTrue(read(stream, 2, 1, ref execution, ref instance));
        Assert.IsTrue(read(stream, 1, 1, ref execution, ref instance));
        Assert.IsFalse(read(stream, 3, 1, ref execution, ref instance));
        Assert.AreEqual("B", execution);
        Assert.AreEqual("A", instance);
        Assert.AreEqual(67, stream.ReadByte());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReadFields_SkipsUnknownAndPartiallyConsumedFieldsWithoutLosingState(bool stateful)
    {
        using var stream = new MemoryStream(
        [
            .. BitConverter.GetBytes((ushort)3),
            .. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes(2), 10, 99,
            .. BitConverter.GetBytes((ushort)9), .. BitConverter.GetBytes(1), 42,
            .. BitConverter.GetBytes((ushort)2), .. BitConverter.GetBytes(1), 20,
        ]);
        List<(ushort Id, int Size)> fields = [];
        int result = ReadFields(stream, stateful, (input, id, size, state) =>
        {
            fields.Add((id, size));
            return id == 9 ? null : state + input.ReadByte();
        });

        Assert.AreSequenceEqual(new (ushort Id, int Size)[] { (1, 2), (9, 1), (2, 1) }, fields);
        Assert.AreEqual(30, result);
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    public void ReadFields_SkipsUnknownPayloadBeforeReadingTheNextField()
    {
        using var stream = new MemoryStream(
        [
            .. BitConverter.GetBytes((ushort)2),
            .. BitConverter.GetBytes((ushort)9),
            .. BitConverter.GetBytes(7),
            .. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes(1), (byte)'A',
            .. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes(1), (byte)'B',
        ]);
        List<byte> values = [];
        Bind<Action<Stream, Func<ushort, int, bool>>>("ReadFields")(stream, (id, _) =>
        {
            if (id != 1)
            {
                return false;
            }

            values.Add((byte)stream.ReadByte());
            return true;
        });

        Assert.AreSequenceEqual(new byte[] { (byte)'B' }, values);
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReadFields_RejectsInvalidSizesBeforeDispatchAndDetectsOverread(bool stateful)
    {
        using MemoryStream negative = Field(-1);
        using MemoryStream truncated = Field(2);
        using MemoryStream empty = Field(0);
        Assert.AreEqual("Field 7 has a negative size.", Assert.ThrowsExactly<InvalidDataException>(() => ReadFields(negative, stateful, Unexpected)).Message);
        Assert.AreEqual("Field 7 extends beyond the end of the stream.", Assert.ThrowsExactly<EndOfStreamException>(() => ReadFields(truncated, stateful, Unexpected)).Message);
        Assert.AreEqual("Field 7 consumed more data than its declared size.", Assert.ThrowsExactly<InvalidDataException>(
            () => ReadFields(empty, stateful, static (input, _, _, _) => input.ReadByte())).Message);

        static MemoryStream Field(int size) => new([.. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes((ushort)7), .. BitConverter.GetBytes(size), 42]);
        static int? Unexpected(Stream input, ushort id, int size, int state) => throw new AssertFailedException("Invalid field dispatched.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReadFields_RejectsFieldEndBeyondMaximumStreamPosition(bool stateful)
    {
        using var stream = new FieldAtEndOfStream();
        Assert.ThrowsExactly<OverflowException>(() => ReadFields(stream, stateful, static (_, _, _, _) => null));
    }

    [TestMethod]
    public void ReadFieldPayload_EmptySliceNeverReadsFromUnderlyingStream()
    {
        using var stream = new ReadGuardStream();
        Func<Stream, int, Func<Stream, int>, int> read = Bind<Func<Stream, int, Func<Stream, int>, int>>("ReadFieldPayload", typeof(int));
        Assert.AreEqual(-1, read(stream, 0, static payload =>
        {
            byte[] buffer = [42];
            Assert.AreEqual(0, payload.Read(buffer, 0, 1));
#if NET
            Assert.AreEqual(0, payload.Read(buffer.AsSpan()));
#endif
            return payload.ReadByte();
        }));
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(2)]
    public void ReadFieldPayload_InvalidSizeDoesNotDispatchToReader(int size)
    {
        Func<Stream, int, Func<Stream, int>, int> read = Bind<Func<Stream, int, Func<Stream, int>, int>>("ReadFieldPayload", typeof(int));
        using var stream = new MemoryStream([42]);
        Assert.ThrowsExactly<InvalidDataException>(() => read(stream, size, static payload => payload.ReadByte()));
        Assert.AreEqual(0L, stream.Position);
    }

    [TestMethod]
    public void ReadFieldPayload_AcceptsPayloadThatFillsTheRemainingStream()
    {
        Func<Stream, int, Func<Stream, int>, int> read = Bind<Func<Stream, int, Func<Stream, int>, int>>("ReadFieldPayload", typeof(int));
        using var stream = new MemoryStream([65, 66]);
        Assert.AreEqual(2, read(stream, 2, payload =>
        {
            byte[] bytes = new byte[2];
            Assert.AreEqual(2, payload.Read(bytes, 0, bytes.Length));
            Assert.AreSequenceEqual(new byte[] { 65, 66 }, bytes);
            return bytes.Length;
        }));
        Assert.AreEqual(stream.Length, stream.Position);
    }

    [TestMethod]
    public void ReadFieldPayload_RestrictsReadsAndSeeksToTheDeclaredSlice()
    {
        Func<Stream, int, Func<Stream, int>, int> read = Bind<Func<Stream, int, Func<Stream, int>, int>>("ReadFieldPayload", typeof(int));
        using var stream = new MemoryStream([99, 10, 20, 30, 42]) { Position = 1 };
        Assert.AreEqual(30, read(stream, 3, payload =>
        {
            Assert.IsTrue(payload.CanRead);
            Assert.IsTrue(payload.CanSeek);
            Assert.IsFalse(payload.CanWrite);
            Assert.AreEqual(3L, payload.Length);
            Assert.AreEqual(0L, payload.Position);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => payload.Position = -1);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => payload.Position = 4);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => payload.Seek(0, (SeekOrigin)9));
            Assert.ThrowsExactly<NotSupportedException>(() => payload.SetLength(0));
            Assert.ThrowsExactly<NotSupportedException>(() => payload.WriteByte(1));
            Assert.AreEqual(3L, payload.Seek(0, SeekOrigin.End));
            Assert.AreEqual(1L, payload.Seek(1, SeekOrigin.Begin));
            byte[] buffer = new byte[4];
            Assert.AreEqual(2, payload.Read(buffer, 1, 3));
            Assert.AreSequenceEqual(new byte[] { 0, 20, 30, 0 }, buffer);
            Assert.AreEqual(0, payload.Read(buffer, 0, 1));
            Assert.AreEqual(-1, payload.ReadByte());
            Assert.AreEqual(0L, payload.Seek(-3, SeekOrigin.Current));
#if NET
            Assert.AreEqual(3, payload.Read(buffer.AsSpan()));
            Assert.AreSequenceEqual(new byte[] { 10, 20, 30, 0 }, buffer);
            Assert.AreEqual(0, payload.Read(buffer.AsSpan()));
#endif
            Assert.AreEqual(2L, payload.Seek(-1, SeekOrigin.End));
            return payload.ReadByte();
        }));
        Assert.AreEqual(42, stream.ReadByte());
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(2)]
    public void ReadString_RejectsInvalidLengthBeforeConsumingBytes(int size)
    {
        Func<Stream, string> read = Bind<Func<Stream, string>>("ReadString");
        using var stream = new MemoryStream([.. BitConverter.GetBytes(size), 42]);
        Assert.AreEqual($"Payload size {size} is invalid for the remaining stream.", Assert.ThrowsExactly<InvalidDataException>(() => read(stream)).Message);
        Assert.AreEqual(42, stream.ReadByte());
    }

    private static MemoryStream CollectionPayload(int count, int remainingBytes)
    {
        byte[] bytes = new byte[(2 * sizeof(int)) + remainingBytes];
        BitConverter.GetBytes(count).CopyTo(bytes, sizeof(int));
        return new MemoryStream(bytes) { Position = sizeof(int) };
    }

    private int ReadFields(Stream stream, bool stateful, Func<Stream, ushort, int, int, int?> callback)
    {
        if (stateful)
        {
            Func<Stream, int, Func<Stream, ushort, int, int, int?>, int> read = Bind<Func<Stream, int, Func<Stream, ushort, int, int, int?>, int>>("ReadFields", typeof(int));
            return read(stream, 0, callback);
        }

        int state = 0;
        Bind<Action<Stream, Func<ushort, int, bool>>>("ReadFields")(stream, (id, size) =>
        {
            int? next = callback(stream, id, size, state);
            state = next ?? state;
            return next.HasValue;
        });
        return state;
    }

    private T Bind<T>(string name, Type? typeArgument = null)
        where T : Delegate
    {
        Type serializer = SerializerAssembly.GetType("Microsoft.Testing.Platform.IPC.Serializers.BaseSerializer", throwOnError: true)!;
        const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        Type[] parameters = [.. typeof(T).GetMethod("Invoke")!.GetParameters().Select(static p => p.ParameterType)];
        MethodInfo method = typeArgument is null
            ? serializer.GetMethod(name, Flags, null, parameters, null)!
            : serializer.GetMethods(Flags).Single(m => m.Name == name && m.IsGenericMethodDefinition).MakeGenericMethod(typeArgument);
        return (T)method.CreateDelegate(typeof(T));
    }

    private sealed class ReadGuardStream() : MemoryStream([42])
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new AssertFailedException("Unexpected underlying read.");

#if NET
        public override int Read(Span<byte> buffer) => throw new AssertFailedException("Unexpected underlying read.");
#endif
    }

    private sealed class FieldAtEndOfStream() : MemoryStream([.. BitConverter.GetBytes((ushort)1), .. BitConverter.GetBytes((ushort)7), .. BitConverter.GetBytes(1)])
    {
        public override long Length => long.MaxValue;

        public override long Position
        {
            get => long.MaxValue - (base.Length - base.Position);
            set => throw new NotSupportedException();
        }
    }
}
