// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.Testing.Platform.IPC;
using Microsoft.Testing.Platform.IPC.Serializers;
using Microsoft.Testing.Platform.TestHost;

namespace Microsoft.Testing.Platform.Hosts;

[Embedded]
internal sealed class TestHostControllerProgressRequestSerializer : NamedPipeSerializer<TestHostControllerProgressRequest>, INamedPipeSerializer
{
    private const int SerializerId = 19;

    public override int Id => SerializerId;

    protected override TestHostControllerProgressRequest DeserializeCore(Stream stream)
        => new(new SessionUid(ReadString(stream)), ReadLong(stream), ReadLong(stream), ReadBool(stream));

    protected override void SerializeCore(TestHostControllerProgressRequest objectToSerialize, Stream stream)
    {
        WriteString(stream, objectToSerialize.SessionUid.Value);
        WriteLong(stream, objectToSerialize.CompletedUnits);
        WriteLong(stream, objectToSerialize.TotalUnits);
        WriteBool(stream, objectToSerialize.IsPlanSealed);
    }
}
