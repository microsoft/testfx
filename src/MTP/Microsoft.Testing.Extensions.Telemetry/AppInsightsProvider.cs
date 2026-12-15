// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Security.Cryptography;

#if NETCOREAPP
using System.Threading.Channels;
#endif

using Microsoft.Testing.Platform;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
#if !NETCOREAPP
using Microsoft.Testing.Platform.Messages;
#endif
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.Telemetry;

namespace Microsoft.Testing.Extensions.Telemetry;

/// <summary>
/// Allows to log telemetry events via AppInsights.
/// </summary>
internal sealed partial class AppInsightsProvider :
    ITelemetryCollector,
#if NETCOREAPP
    IAsyncDisposable,
#endif
    IDisposable
{
    // Note: We're currently using the same environment variable as dotnet CLI.
    public static readonly string SessionIdEnvVar = "TESTINGPLATFORM_APPINSIGHTS_SESSIONID";

    // Experimental: set to "otel" to opt into OpenTelemetry; Application Insights remains the default.
    public static readonly string TelemetryClientEnvVar = "TESTINGPLATFORM_TELEMETRY_CLIENT";

    // Experimental: overrides the Azure Monitor connection string used by the OpenTelemetry client (e.g. a local capture endpoint).
    public static readonly string ConnectionStringEnvVar = "TESTINGPLATFORM_TELEMETRY_CONNECTIONSTRING";

    private static bool ContinueOnCapturedContext => false;

    // Allows us to correlate events produced from the same process.
    // Not calling this ProcessId, because it has a different meaning.
    private static readonly string CurrentReporterId = Guid.NewGuid().ToString();
    private readonly string _currentSessionId;
    private readonly bool _isCi;
    private readonly IEnvironment _environment;
    private readonly CancellationToken _stopToken;
    private readonly IClock _clock;
    private readonly ITelemetryInformation _telemetryInformation;
    private readonly ITelemetryClientFactory _telemetryClientFactory;
    private readonly bool _isDevelopmentRepository;
    private readonly ILogger<AppInsightsProvider> _logger;
    private readonly Task _telemetryTask;
    private readonly CancellationTokenSource _flushTimeoutOrStop = new();
#if NETCOREAPP
    private readonly Channel<(string EventName, IDictionary<string, object> ParamsMap)> _payloads;
#else
    private readonly SingleConsumerUnboundedChannel<(string EventName, IDictionary<string, object> ParamsMap)> _payloads;
#endif
#if DEBUG
    // Telemetry properties that are allowed to contain unhashed information.
    private static readonly HashSet<string> KnownUnhashedProperties =
    [
        TelemetryProperties.VersionPropertyName,
        TelemetryProperties.ReporterIdPropertyName,
        TelemetryProperties.SessionId,
        TelemetryProperties.CopilotAgentSessionIdPropertyName,
        TelemetryProperties.HostProperties.TestingPlatformVersionPropertyName,
        TelemetryProperties.HostProperties.FrameworkDescriptionPropertyName,
        TelemetryProperties.HostProperties.OSDescriptionPropertyName,
        TelemetryProperties.HostProperties.RuntimeIdentifierPropertyName,
        TelemetryProperties.HostProperties.ApplicationModePropertyName,
        TelemetryProperties.HostProperties.ExitCodePropertyName,
        TelemetryProperties.HostProperties.ExtensionsPropertyName,
        TelemetryProperties.HostProperties.ClientNamePropertyName,
        TelemetryProperties.HostProperties.ClientVersionPropertyName,

        // MSTest session telemetry (see MSTestTelemetryDataCollector). These carry aggregated
        // counts, anonymized SHA256 type hashes inside JSON envelopes, and well-known enum/string
        // values - none of them contain unhashed user-identifying data.
        "mstest.config_source",
        "mstest.attribute_usage",
        "mstest.custom_test_method_types",
        "mstest.custom_test_class_types",
        "mstest.assertion_usage",
        "mstest.assertion_failure_usage",
        "mstest.execution.outcomes",
        "mstest.execution.fixture_failures",
        "mstest.attribute.parallelize_scope",
        "mstest.data_driven.rows_buckets",
        "mstest.data_driven.source_kinds",
        "mstest.setting.output_capture_mode",
        "mstest.setting.parallelization_scope",
    ];
#endif

    private ITelemetryClient? _client;
    private bool _isDisposed;

    public AppInsightsProvider(
        IEnvironment environment,
        ITestApplicationCancellationTokenSource testApplicationCancellationTokenSource,
        ITask task,
        ILoggerFactory loggerFactory,
        IClock clock,
        IConfiguration configuration,
        ITelemetryInformation telemetryInformation,
        ITelemetryClientFactory telemetryClientFactory,
        string sessionId)
        : this(environment, testApplicationCancellationTokenSource.CancellationToken, task, loggerFactory, clock, configuration, telemetryInformation, telemetryClientFactory, sessionId)
    {
    }

    public AppInsightsProvider(
        IEnvironment environment,
        CancellationToken stopToken,
        ITask task,
        ILoggerFactory loggerFactory,
        IClock clock,
        IConfiguration configuration,
        ITelemetryInformation telemetryInformation,
        ITelemetryClientFactory telemetryClientFactory,
        string sessionId)
    {
        _ = bool.TryParse(configuration[PlatformConfigurationConstants.PlatformTelemetryIsDevelopmentRepository], out _isDevelopmentRepository);
        _isCi = new CIEnvironmentDetector(environment).IsCIEnvironment();
        _environment = environment;
        _currentSessionId = sessionId;
        _stopToken = stopToken;
        _clock = clock;
        _telemetryInformation = telemetryInformation;
        _telemetryClientFactory = telemetryClientFactory;

#if NETCOREAPP
        _payloads = Channel.CreateUnbounded<(string EventName, IDictionary<string, object> ParamsMap)>(CreatePayloadChannelOptions());
#else
        _payloads = new SingleConsumerUnboundedChannel<(string EventName, IDictionary<string, object> ParamsMap)>();
#endif

        // On single-threaded wasm runtimes (browser-wasm / wasi-wasm) there is no thread pool, so the
        // background ingest loop would never run and Dispose's blocking
        // _telemetryTask.Wait(...) would throw PlatformNotSupportedException. Telemetry requires a
        // background sender, so skip the loop entirely there and keep Dispose non-blocking by leaving
        // the task completed. LogEventAsync short-circuits in this mode, so no events are queued.
        _telemetryTask = StartTelemetryTaskAsync(
            RuntimeFeatureHelper.IsMultiThreaded,
            task,
            IngestLoopAsync,
            _stopToken);
        _logger = loggerFactory.CreateLogger<AppInsightsProvider>();
    }

#if NETCOREAPP
    private static UnboundedChannelOptions CreatePayloadChannelOptions()
        => new()
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        };
#endif

    private static Task StartTelemetryTaskAsync(bool isMultiThreaded, ITask task, Func<Task> ingestLoop, CancellationToken cancellationToken)
    {
        if (!isMultiThreaded)
        {
            return Task.CompletedTask;
        }

#if NETCOREAPP
        return task.Run(ingestLoop, cancellationToken);
#else
        return task.RunLongRunning(ingestLoop, "AppInsights telemetry ingest", cancellationToken);
#endif
    }

    // Start ingesting events, initializing the telemetry client only when there is data to send.
    private async Task IngestLoopAsync()
    {
        if (_stopToken.IsCancellationRequested)
        {
            return;
        }

        DateTimeOffset? lastLoggedError = null;
#if NETCOREAPP
        using CancellationTokenRegistration stopRegistration = _stopToken.Register(_flushTimeoutOrStop.Cancel);
#else
        using CancellationTokenRegistration stopRegistration = _stopToken.Register(() =>
        {
            _flushTimeoutOrStop.Cancel();
            _payloads.Complete();
        });
#endif

        try
        {
#if NETCOREAPP
            while (await _payloads.Reader.WaitToReadAsync(_flushTimeoutOrStop.Token).ConfigureAwait(ContinueOnCapturedContext))
#else
#pragma warning disable VSTHRD103 // The consumer runs on a dedicated thread; synchronous waiting prevents thread-pool starvation.
            while (_payloads.WaitToRead())
#pragma warning restore VSTHRD103
#endif
            {
                if (_client is null)
                {
                    try
                    {
                        _client = _telemetryClientFactory.Create(_currentSessionId, _environment.OsVersion);
                    }
                    catch (Exception e)
                    {
                        await _logger.LogErrorAsync("Failed to initialize telemetry client", e).ConfigureAwait(ContinueOnCapturedContext);
                        return;
                    }
                }

#if NETCOREAPP
                {
                    (string eventName, IDictionary<string, object> paramsMap) = await _payloads.Reader.ReadAsync().ConfigureAwait(ContinueOnCapturedContext);
#else
                while (_payloads.TryRead(out (string EventName, IDictionary<string, object> ParamsMap) payload))
                {
                    if (_flushTimeoutOrStop.Token.IsCancellationRequested)
                    {
                        return;
                    }

                    (string eventName, IDictionary<string, object> paramsMap) = payload;
#endif

                    // Add common properties.
                    paramsMap.Add(TelemetryProperties.VersionPropertyName, _telemetryInformation.Version);
                    paramsMap.Add(TelemetryProperties.SessionId, _currentSessionId);
                    paramsMap.Add(TelemetryProperties.ReporterIdPropertyName, CurrentReporterId);
                    paramsMap.Add(TelemetryProperties.IsCIPropertyName, _isCi.AsTelemetryBool());

                    if (_isDevelopmentRepository)
                    {
                        paramsMap.Add(TelemetryProperties.HostProperties.IsDevelopmentRepositoryPropertyName, TelemetryProperties.True);
                    }

                    var metrics = new Dictionary<string, double>();
                    var properties = new Dictionary<string, string>();

                    foreach (KeyValuePair<string, object> pair in paramsMap)
                    {
                        switch (pair.Value)
                        {
                            // Metrics:
                            case double value:
                                metrics.Add(pair.Key, value);
                                break;
                            case DateTimeOffset value:
                                metrics.Add(pair.Key, ToUnixTimeNanoseconds(value));
                                break;

                            // Properties:
#if DEBUG
                            case string value:
                                properties.Add(pair.Key, AssertHashed(pair.Key, value, static (condition, message) => RoslynDebug.Assert(condition, message)));
                                break;
#endif
                            case bool value:
                                properties.Add(pair.Key, value.AsTelemetryBool());
                                break;
                            default:
                                properties.Add(pair.Key, pair.Value?.ToString() ?? string.Empty);
                                break;
                        }
                    }

                    if (_logger.IsEnabled(LogLevel.Trace))
                    {
                        StringBuilder builder = new();
                        builder.AppendLine(CultureInfo.InvariantCulture, $"Send telemetry event: {eventName}");
                        foreach (KeyValuePair<string, string> kvp in properties)
                        {
                            builder.AppendLine(CultureInfo.InvariantCulture, $"    {kvp.Key}: {kvp.Value}");
                        }

                        foreach (KeyValuePair<string, double> kvp in metrics)
                        {
                            builder.AppendLine(CultureInfo.InvariantCulture, $"    {kvp.Key}: {kvp.Value.ToString("f", CultureInfo.InvariantCulture)}");
                        }

                        await _logger.LogTraceAsync(builder.ToString()).ConfigureAwait(ContinueOnCapturedContext);
                    }

                    try
                    {
                        _client.TrackEvent(eventName, properties, metrics);
                    }
                    catch (Exception ex)
                    {
                        // If we have a lot of issues with the network we could have a lot of logs here.
                        // We log one error every 3 seconds.
                        // We could do better back-pressure.
                        if (_logger.IsEnabled(LogLevel.Error) && (!lastLoggedError.HasValue || (_clock.UtcNow - lastLoggedError.Value).TotalSeconds > 3))
                        {
                            await _logger.LogErrorAsync("Error during telemetry report.", ex).ConfigureAwait(ContinueOnCapturedContext);
                            lastLoggedError = _clock.UtcNow;
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // This is expected when the test application is shutting down or if flush timeout.
        }
        finally
        {
            // Single best-effort flush at end-of-loop so all queued events ship in one network
            // round-trip rather than one per event. Per-event flushing previously serialized the
            // ingest loop on the AppInsights ingestion call and, on slow Linux CI networks, could
            // exhaust the 3-second Dispose timeout before later payloads (e.g. mstest sessionexit)
            // were even read from the channel.
            try
            {
                _client?.Flush();
            }
            catch (Exception ex)
            {
                if (_logger.IsEnabled(LogLevel.Error))
                {
                    await _logger.LogErrorAsync("Error during telemetry flush.", ex).ConfigureAwait(ContinueOnCapturedContext);
                }
            }
        }
    }

    private static double ToUnixTimeNanoseconds(DateTimeOffset value) =>

        // The magic number is DateTimeOffset.UnixEpoch.Ticks in newer TFMs.
        // We multiply by 100 because Ticks are 100 ns, and we want to report ns.
        (value.UtcTicks - 621355968000000000L) * 100;

    private static string NormalizeCopilotAgentSessionId(string? sessionId)
    {
        if (RoslynString.IsNullOrEmpty(sessionId))
        {
            return "not_present";
        }

        if (GetCopilotSessionUuidPattern().IsMatch(sessionId))
        {
            return sessionId;
        }

        // Unlike HashWithNormalizedCasing, Copilot hashes the original UTF-8 bytes.
        using var sha256 = SHA256.Create();
        byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(sessionId));
#if NET9_0_OR_GREATER
        return Convert.ToHexStringLower(hash);
#else
        return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
#endif
    }

    // Match the SDK/Copilot contract: canonical UUID versions 1-8 with RFC variant, or nil.
#if NET7_0_OR_GREATER
    [GeneratedRegex(@"\A(?:[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}|00000000-0000-0000-0000-000000000000)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GetCopilotSessionUuidPattern();
#else
    private static Regex GetCopilotSessionUuidPattern()
        => new(
            @"\A(?:[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}|00000000-0000-0000-0000-000000000000)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
#endif

#if DEBUG
    private static string AssertHashed(string key, string value, Action<bool, string> assert)
    {
        if (value is TelemetryProperties.True or TelemetryProperties.False)
        {
            return value;
        }

        if (IsValidHash(value))
        {
            return value;
        }

        if (IsKnownUnhashedProperty(key))
        {
            return value;
        }

        assert(false, $"Telemetry entry '{key}' contains an unhashed string value '{value}'. Strings need to be hashed using {nameof(Sha256Hasher)}.{nameof(Sha256Hasher.HashWithNormalizedCasing)}(), or white-listed.");
        return value;
    }

    private static bool IsValidHash(string value)
        => value.Length == 64 && GetValidHashPattern().IsMatch(value);

    private static bool IsKnownUnhashedProperty(string key)
        => KnownUnhashedProperties.Contains(key);

#if NET7_0_OR_GREATER
    [GeneratedRegex("[a-f0-9]{64}")]
    private static partial Regex GetValidHashPattern();
#else
    private static Regex GetValidHashPattern()
        => new("[a-f0-9]{64}");
#endif
#endif

    public Task LogEventAsync(string eventName, IDictionary<string, object> paramsMap, CancellationToken cancellationToken)
        => LogEventCoreAsync(eventName, paramsMap, RuntimeFeatureHelper.IsMultiThreaded, cancellationToken);

    internal
#if NETCOREAPP
        async
#endif
        Task LogEventCoreAsync(string eventName, IDictionary<string, object> paramsMap, bool isMultiThreaded, CancellationToken cancellationToken)
    {
        // On single-threaded wasm runtimes there is no background ingest loop draining the channel
        // (see the constructor). Short-circuit here so events aren't queued into the unbounded channel
        // and telemetry is a true no-op instead of growing memory for the lifetime of the process.
        if (!isMultiThreaded)
        {
#if NETCOREAPP
            return;
#else
            return Task.CompletedTask;
#endif
        }

#if !NETCOREAPP
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }
#endif

        // Capture context before queueing; the environment and caller's dictionary can change.
        var payload = new Dictionary<string, object>(paramsMap)
        {
            [TelemetryProperties.IsLLMPropertyName] = new LLMEnvironmentDetector(_environment).IsLLMEnvironment(),
            [TelemetryProperties.CopilotAgentSessionIdPropertyName] =
                NormalizeCopilotAgentSessionId(_environment.GetEnvironmentVariable("COPILOT_AGENT_SESSION_ID")),
        };

#if NETCOREAPP
        await _payloads.Writer.WriteAsync((eventName, payload), cancellationToken).ConfigureAwait(ContinueOnCapturedContext);
#else
        _payloads.Write((eventName, payload));
        return Task.CompletedTask;
#endif
    }

    // Adding dispose on graceful shutdown per https://github.com/microsoft/ApplicationInsights-dotnet/issues/1152#issuecomment-518742922
    public void Dispose()
    {
#if NETCOREAPP
        _payloads.Writer.Complete();
#else
        _payloads.Complete();
#endif
        if (!_isDisposed)
        {
            int flushForSeconds = 3;
            if (!_telemetryTask.Wait(TimeSpan.FromSeconds(flushForSeconds)))
            {
                _flushTimeoutOrStop.Cancel();
                _logger.LogWarning($"Telemetry task didn't flush after '{flushForSeconds}', some payload could be lost");
            }

            _isDisposed = true;
        }
    }

#if NETCOREAPP
    public async ValueTask DisposeAsync()
    {
        _payloads.Writer.Complete();
        if (_isDisposed)
        {
            return;
        }

        await WaitForTelemetryTaskAsync(_telemetryTask, _flushTimeoutOrStop, _logger, flushForSeconds: 3).ConfigureAwait(ContinueOnCapturedContext);
        _isDisposed = true;
    }

    private static async Task WaitForTelemetryTaskAsync(
        Task telemetryTask,
        CancellationTokenSource flushTimeoutOrStop,
        ILogger logger,
        int flushForSeconds)
    {
        try
        {
            await telemetryTask.TimeoutAfterAsync(TimeSpan.FromSeconds(flushForSeconds)).ConfigureAwait(ContinueOnCapturedContext);
        }
        catch (TimeoutException)
        {
            await flushTimeoutOrStop.CancelAsync().ConfigureAwait(ContinueOnCapturedContext);
            await logger.LogWarningAsync($"Telemetry task didn't flush after '{flushForSeconds}', some payload could be lost").ConfigureAwait(ContinueOnCapturedContext);
        }
    }
#endif
}
