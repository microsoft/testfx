// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction.Resources;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Extensions.Reproduction;

/// <summary>
/// Records the order, timing and outcome of every test that runs in this test host process.
/// </summary>
internal sealed class ReproductionRecorder : IDataConsumer
{
    private readonly ReproductionTimeline _timeline;
    private readonly IClock _clock;
    private readonly bool _isEnabled;

    public ReproductionRecorder(IServiceProvider serviceProvider, ReproductionTimeline timeline)
    {
        _timeline = timeline;
        _clock = serviceProvider.GetClock();
        _isEnabled = ReproductionCommandLineOptionsProvider.IsRecordingEnabled(serviceProvider.GetCommandLineOptions());
        _timeline.Start(_clock.UtcNow);
    }

    public Type[] DataTypesConsumed => [typeof(TestNodeUpdateMessage)];

    public string Uid => nameof(ReproductionRecorder);

    public string Version => ExtensionVersion.DefaultSemVer;

    public string DisplayName => ExtensionResources.ExtensionDisplayName;

    public string Description => ExtensionResources.ExtensionDescription;

    public Task<bool> IsEnabledAsync() => Task.FromResult(_isEnabled);

    public Task ConsumeAsync(IDataProducer dataProducer, IData value, CancellationToken cancellationToken)
    {
        if (value is TestNodeUpdateMessage { TestNode: { } node })
        {
            TestNodeStateProperty? state = node.Properties.SingleOrDefault<TestNodeStateProperty>();
            string? outcome = state switch
            {
                null or DiscoveredTestNodeStateProperty => null,
                InProgressTestNodeStateProperty => string.Empty,
                PassedTestNodeStateProperty => ReproductionOutcomes.Passed,
                FailedTestNodeStateProperty => ReproductionOutcomes.Failed,
                ErrorTestNodeStateProperty => ReproductionOutcomes.Error,
                TimeoutTestNodeStateProperty => ReproductionOutcomes.Timeout,
                SkippedTestNodeStateProperty => ReproductionOutcomes.Skipped,
                _ => ReproductionOutcomes.Error,
            };

            if (outcome is not null)
            {
                // A superseded in-process retry attempt is not the test's result: the platform ignores it for the exit
                // code, so the recipe and the probe verification must ignore it too.
                if (outcome.Length > 0 && node.Properties.SingleOrDefault<RetryAttemptProperty>() is { IsSuperseded: true })
                {
                    return Task.CompletedTask;
                }

                TimingInfo? timing = node.Properties.SingleOrDefault<TimingProperty>()?.GlobalTiming;
                _timeline.Record(dataProducer, node.Uid.Value, node.DisplayName, outcome.Length == 0 ? null : outcome, _clock.UtcNow, timing);
            }
        }

        return Task.CompletedTask;
    }
}
