// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NETCOREAPP
using System.Threading.Channels;

using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Telemetry;

namespace Microsoft.Testing.Platform.Messages;

internal sealed partial class AsyncConsumerDataProcessor
{
    private readonly Channel<AsyncConsumerDataProcessorMessage> _channel = Channel.CreateUnbounded<AsyncConsumerDataProcessorMessage>(new UnboundedChannelOptions
    {
        // We process only 1 data at a time
        SingleReader = true,

        // We don't know how many threads will call the publish on the message bus
        SingleWriter = false,

        // We want to unlink the publish that's the message bus
        AllowSynchronousContinuations = false,
    });

    public async Task PublishAsync(
        IDataProducer dataProducer,
        IData data,
        PlatformActivityContext? executionActivityContext)
    {
        await _channel.Writer.WriteAsync(
            AsyncConsumerDataProcessorMessage.CreateData(dataProducer, data, executionActivityContext),
            _cancellationToken).ConfigureAwait(false);

        // A drain must not snapshot a payload's count before that payload is visible to its marker.
        Interlocked.Increment(ref _receivedCount);
    }

    private void CompleteWriter() => _channel.Writer.TryComplete();

    private async Task<bool> TryWriteDrainMarkerAsync(TaskCompletionSource<bool> drainMarker)
    {
        try
        {
            await _channel.Writer.WriteAsync(AsyncConsumerDataProcessorMessage.CreateDrainMarker(drainMarker), _cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (ChannelClosedException)
        {
            return false;
        }
        catch (OperationCanceledException oc) when (oc.CancellationToken == _cancellationToken)
        {
            return false;
        }
    }
}
#endif
