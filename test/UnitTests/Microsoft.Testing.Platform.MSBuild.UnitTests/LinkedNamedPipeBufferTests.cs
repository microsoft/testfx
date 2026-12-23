// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedNamedPipeBufferTests(TestContext testContext)
{
    [TestMethod]
    public async Task ReadNextMessage_AfterLongerWrite_ExposesOnlyTheIncomingPayloadAsync()
    {
        byte[] outgoingPayload = [.. Enumerable.Range(0, 100).Select(i => (byte)i)];
        byte[] incomingPayload = [0xA1, 0xB2, 0xC3];
        foreach (Type client in LinkedPlatformHelpersTests.GetLinkedTypes("IPC.NamedPipeClient"))
        {
            Type serializerInterface = client.Assembly.GetType("Microsoft.Testing.Platform.IPC.INamedPipeSerializer", throwOnError: true)!;
            var serializer = (RawPayloadSerializerProxy)DispatchProxy.Create(serializerInterface, typeof(RawPayloadSerializerProxy));
            serializer.SerializerId = 419;

            object endpoint = Activator.CreateInstance(client, $"unused-{Guid.NewGuid():N}")!;
            using var disposableEndpoint = (IDisposable)endpoint;
            client.GetMethod("RegisterSerializer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                .Invoke(endpoint, [serializer, typeof(byte[])]);

            MethodInfo writeMessage = client.GetMethod(
                "WriteMessageAsync",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                [typeof(Stream), serializerInterface, typeof(object), typeof(CancellationToken), typeof(bool)],
                modifiers: null)!;
            MethodInfo readMessage = client.GetMethod(
                "ReadNextMessageAsync",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                [typeof(Stream), typeof(CancellationToken), typeof(int)],
                modifiers: null)!;

            using var sink = new MemoryStream();
            await (Task)writeMessage.Invoke(endpoint, [sink, serializer, outgoingPayload, testContext.CancellationToken, false])!;

            using var frame = new MemoryStream();
            frame.Write(BitConverter.GetBytes(sizeof(int) + incomingPayload.Length));
            frame.Write(BitConverter.GetBytes(serializer.SerializerId));
            frame.Write(incomingPayload);
            frame.Position = 0;

            object? received = await (Task<object?>)readMessage.Invoke(endpoint, [frame, testContext.CancellationToken, int.MaxValue])!;

            Assert.AreSequenceEqual(incomingPayload, (byte[])received!, client.Assembly.GetName().Name);
        }
    }

    public class RawPayloadSerializerProxy : DispatchProxy
    {
        public int SerializerId { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case "get_Id":
                    return SerializerId;
                case "Serialize":
                    byte[] payload = (byte[])args![0]!;
                    ((Stream)args[1]!).Write(payload, 0, payload.Length);
                    return null;
                case "Deserialize":
                    // Read to the end of the stream so any stale trailing bytes become part of the result.
                    var stream = (Stream)args![0]!;
                    using (var remaining = new MemoryStream())
                    {
                        stream.CopyTo(remaining);
                        return remaining.ToArray();
                    }

                default:
                    throw new NotSupportedException($"Unexpected serializer method: {targetMethod.Name}.");
            }
        }
    }
}
