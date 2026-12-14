// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if !NETCOREAPP
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Telemetry;

namespace Microsoft.Testing.Platform.Messages;

internal sealed partial class AsyncConsumerDataProcessor
{
    private readonly SingleConsumerUnboundedChannel<AsyncConsumerDataProcessorMessage> _channel = new();

    public Task PublishAsync(
        IDataProducer dataProducer,
        IData data,
        PlatformActivityContext? executionActivityContext)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        _channel.Write(AsyncConsumerDataProcessorMessage.CreateData(dataProducer, data, executionActivityContext));

        // A drain must not snapshot a payload's count before that payload is visible to its marker.
        Interlocked.Increment(ref _receivedCount);
        return Task.CompletedTask;
    }

    private void CompleteWriter() => _channel.Complete();

    private Task<bool> TryWriteDrainMarkerAsync(TaskCompletionSource<bool> drainMarker)
    {
        try
        {
            _channel.Write(AsyncConsumerDataProcessorMessage.CreateDrainMarker(drainMarker));
            return Task.FromResult(true);
        }
        catch (InvalidOperationException)
        {
            return Task.FromResult(false);
        }
    }
}
#endif
