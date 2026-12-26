// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Platform.Helpers;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class AzureDevOpsHistoryClientTests
{
    [TestMethod]
    public async Task GetAnalyticsHistoryAsync_CombinesPagedOutcomeCountsAndWeightedDurationsByTest()
    {
        const string Endpoint = "https://analytics.dev.azure.com/example/testfx/_odata/v4.0-preview/TestResults";
        ScriptedHandler handler = new(
            () => Response(HttpStatusCode.OK, """
                {
                  "value": [
                    {"Test":{"FullyQualifiedTestName":"Suite.First"},"Outcome":"Passed","Bucket":0,"Count":8},
                    {"Test":{"FullyQualifiedTestName":"Suite.First"},"Outcome":"Passed","Bucket":1.0,"Count":95},
                    {"Test":{"FullyQualifiedTestName":"Suite.Second"},"Outcome":"Failed","Bucket":12,"Count":2}
                  ],
                  "@odata.nextLink": "?$skiptoken=page2"
                }
                """),
            () => Response(HttpStatusCode.OK, """
                {"value":[
                    {"Test":{"FullyQualifiedTestName":"Suite.First"},"Outcome":"Failed","Bucket":4,"Count":4},
                    {"Test":{"FullyQualifiedTestName":"Suite.First"},"Outcome":"Failed","Bucket":9,"Count":1}
                ]}
                """));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);
        DateTimeOffset end = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        AzureDevOpsHistoryQuery query = new("https://dev.azure.com/example/", "testfx", "token", "209", end.AddDays(-1), end);

        (Dictionary<string, FlakyStats> flaky, Dictionary<string, DurationHistoryStats> durations) =
            await client.GetAnalyticsHistoryAsync(query, "Tests'Name", collectDurations: true, CancellationToken.None);

        Assert.AreSequenceEqual(
            [("Suite.First", 103, 5), ("Suite.Second", 0, 2)],
            flaky.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => (pair.Key, pair.Value.PassCount, pair.Value.FailCount)));
        Assert.AreSequenceEqual(
            [("Suite.First", 100, 100d, 400d), ("Suite.Second", 2, 1200d, 1200d)],
            durations.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => (pair.Key, pair.Value.SampleCount, pair.Value.P95Milliseconds, pair.Value.P99Milliseconds)));
        Assert.HasCount(2, handler.Requests);
        Assert.AreEqual(Endpoint, handler.Requests[0].RequestUri!.GetLeftPart(UriPartial.Path));
        Assert.AreEqual(Endpoint + "?$skiptoken=page2", handler.Requests[1].RequestUri!.AbsoluteUri);
        Assert.AreEqual("Bearer", handler.Requests[0].Headers.Authorization!.Scheme);
        Assert.AreEqual("token", handler.Requests[0].Headers.Authorization!.Parameter);
        Assert.AreEqual(
            "filter(Pipeline/PipelineId eq 209 and (Test/ContainerName eq 'Tests''Name.dll' or Test/ContainerName eq 'Tests''Name.exe') and CompletedDate ge 2026-12-21T12:00:00.0000000Z and CompletedDate lt 2026-12-22T12:00:00.0000000Z and (Outcome eq 'Passed' or Outcome eq 'Failed'))/compute(ceiling(DurationSeconds mul 10) as Bucket)/groupby((Test/FullyQualifiedTestName,Outcome,Bucket),aggregate($count as Count))",
            GetQueryParameter(handler.Requests[0], "$apply"));
    }

    [TestMethod]
    [DataRow("https://analytics.dev.azure.com/other/testfx/_odata/v4.0-preview/TestResults")]
    [DataRow("https://unrelated.example/example/testfx/_odata/v4.0-preview/TestResults")]
    public async Task GetAnalyticsHistoryAsync_DoesNotSendJobTokenOutsideQueryEndpoint(string continuation)
    {
        ScriptedHandler handler = new(() => Response(HttpStatusCode.OK, $$"""{"value":[],"@odata.nextLink":"{{continuation}}"}"""));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);
        DateTimeOffset end = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        AzureDevOpsHistoryQuery query = new("https://dev.azure.com/example/", "testfx", "token", "209", end.AddDays(-1), end);

        await Assert.ThrowsExactlyAsync<FormatException>(() => client.GetAnalyticsHistoryAsync(query, "Tests", collectDurations: false, CancellationToken.None));

        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task GetRunsAsync_UsesDefinitionsQueryParameterAndExpectedHeadersAsync()
    {
        Queue<HttpResponseMessage> responses = new([
            CreateRunsResponse("https://example/_apis/test/Runs/1"),
        ]);
        RecordingHttpMessageHandler handler = new(responses);
        using HttpClient httpClient = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), httpClient);

        await client.GetRunsAsync(CreateQuery(), 1, CancellationToken.None).ConfigureAwait(false);

        Assert.HasCount(1, handler.Requests);
        HttpRequestMessage request = handler.Requests[0];
        Uri requestUri = request.RequestUri!;
        Assert.Contains("definitions=123", requestUri.Query);
        Assert.AreEqual("application/json", request.Headers.Accept.Single().MediaType);
        ProductInfoHeaderValue userAgent = request.Headers.UserAgent.Single();
        Assert.AreEqual("Microsoft.Testing.Extensions.AzureDevOpsReport", userAgent.Product?.Name);
    }

    [TestMethod]
    public async Task GetRunsAsync_PagesUntilMaximumRunCountIsReachedAsync()
    {
        Queue<HttpResponseMessage> responses = new([
            CreateRunsResponse(Enumerable.Range(1, 100).Select(static i => $"https://example/_apis/test/Runs/{i}").ToArray()),
            CreateRunsResponse(Enumerable.Range(101, 50).Select(static i => $"https://example/_apis/test/Runs/{i}").ToArray()),
        ]);
        RecordingHttpMessageHandler handler = new(responses);
        using HttpClient httpClient = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), httpClient);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(CreateQuery(), 150, CancellationToken.None).ConfigureAwait(false);

        Assert.AreSequenceEqual(Enumerable.Range(1, 150).Select(static i => $"https://example/_apis/test/Runs/{i}"), runs.Select(static run => run.Url));
        Assert.HasCount(2, handler.Requests);

        // Azure DevOps rejects a runs query whose $top is above 100 with HTTP 500.
        Assert.AreEqual("100", GetQueryParameter(handler.Requests[0], "$top"));
        Assert.AreEqual("0", GetQueryParameter(handler.Requests[0], "$skip"));
        Assert.AreEqual("50", GetQueryParameter(handler.Requests[1], "$top"));
        Assert.AreEqual("100", GetQueryParameter(handler.Requests[1], "$skip"));
    }

    [TestMethod]
    public async Task GetRunsAsync_SplitsWindowIntoSevenDaySlicesFromNewestToOldest()
    {
        ScriptedHandler handler = new([.. Enumerable.Repeat<Func<HttpResponseMessage>>(() => CreateRunsResponse(), 5)]);
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);
        DateTimeOffset max = new(2025, 05, 16, 12, 0, 0, TimeSpan.Zero);
        AzureDevOpsHistoryQuery query = new("https://dev.azure.com/example/", "testfx", "token", "123", max.AddDays(-30), max);

        Assert.IsEmpty(await client.GetRunsAsync(query, 501, CancellationToken.None));

        // Azure DevOps rejects a runs query whose date range exceeds 7 days with HTTP 400.
        Assert.AreSequenceEqual(
            [
                (max.AddDays(-7), max),
                (max.AddDays(-14), max.AddDays(-7)),
                (max.AddDays(-21), max.AddDays(-14)),
                (max.AddDays(-28), max.AddDays(-21)),
                (max.AddDays(-30), max.AddDays(-28)),
            ],
            handler.Requests.Select(static request => (
                DateTimeOffset.Parse(GetQueryParameter(request, "minLastUpdatedDate"), CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(GetQueryParameter(request, "maxLastUpdatedDate"), CultureInfo.InvariantCulture))));
        Assert.IsTrue(handler.Requests.All(static request => GetQueryParameter(request, "definitions") == "123" && GetQueryParameter(request, "$top") == "100"));
    }

    [TestMethod]
    public async Task GetRunsAsync_DeduplicatesBoundaryRunsAndStopsOnceOlderSlicesFillTheCap()
    {
        ScriptedHandler handler = new(
            () => CreateRunsResponse("https://example/run/newest", "https://example/run/boundary"),
            () => CreateRunsResponse("https://example/run/boundary", "https://example/run/older", "https://example/run/oldest"));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);
        DateTimeOffset max = new(2025, 05, 16, 12, 0, 0, TimeSpan.Zero);
        AzureDevOpsHistoryQuery query = new("https://dev.azure.com/example/", "testfx", "token", "123", max.AddDays(-21), max);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(query, 3, CancellationToken.None);

        Assert.AreSequenceEqual(["https://example/run/newest", "https://example/run/boundary", "https://example/run/older"], runs.Select(static run => run.Url));
        Assert.HasCount(2, handler.Requests);
        Assert.AreEqual("1", GetQueryParameter(handler.Requests[1], "$top"));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public async Task GetRunsAsync_NonPositiveLimitDoesNotSendRequests(int maximum)
    {
        ScriptedHandler handler = new();
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        Assert.IsEmpty(await client.GetRunsAsync(CreateQuery(), maximum, CancellationToken.None));
        Assert.IsEmpty(handler.Requests);
    }

    [TestMethod]
    public async Task GetRunsAsync_RepeatedContinuationStopsAndPreservesObservedRuns()
    {
        ScriptedHandler handler = new(
            () => WithContinuation(CreateRunsResponse("https://example/run/first"), "next & token"),
            () => WithContinuation(CreateRunsResponse("https://example/run/second"), "next & token"));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(CreateQuery(), 10, CancellationToken.None);

        Assert.AreSequenceEqual(["https://example/run/first", "https://example/run/second"], runs.Select(run => run.Url));
        Assert.HasCount(2, handler.Requests);
        Assert.Contains("continuationToken=next%20%26%20token", handler.Requests[1].RequestUri!.Query);
        Assert.DoesNotContain("$skip", handler.Requests[1].RequestUri!.Query);
    }

    [TestMethod]
    [DataRow("null", DisplayName = "Null payload")]
    [DataRow("{}", DisplayName = "Missing values")]
    [DataRow("""{"value":null}""", DisplayName = "Null values")]
    [DataRow("""{"value":[{"url":""},{"url":" "},{}]}""", DisplayName = "Invalid run URLs")]
    public async Task GetRunsAsync_EmptyAndInvalidPayloadsReturnNoRuns(string body)
    {
        ScriptedHandler handler = new(() => Response(HttpStatusCode.OK, body));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        Assert.IsEmpty(await client.GetRunsAsync(CreateQuery(), 10, CancellationToken.None));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task GetResultsAsync_FiltersIncompleteRowsAndPreservesDurationAndContinuation()
    {
        string body =
            """
            {"value":[
              {"automatedTestName":"Namespace.First","outcome":"Passed","durationInMs":12.5},
              {"automatedTestName":"","outcome":"Failed"},
              {"automatedTestName":"Namespace.MissingOutcome","outcome":" "},
              {"automatedTestName":"Namespace.Second","outcome":"Failed"}
            ]}
            """;
        ScriptedHandler handler = new(() => WithContinuation(Response(HttpStatusCode.OK, body), "result token"));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        AzureDevOpsTestResultsPage page = await client.GetResultsAsync(CreateQuery(), "https://example/run///", 7, 20, null, CancellationToken.None);

        Assert.AreSequenceEqual(["Namespace.First", "Namespace.Second"], page.Results.Select(result => result.AutomatedTestName));
        Assert.AreSequenceEqual(["Passed", "Failed"], page.Results.Select(result => result.Outcome));
        Assert.AreEqual(12.5, page.Results[0].DurationMilliseconds);
        Assert.IsNull(page.Results[1].DurationMilliseconds);
        Assert.AreEqual("result token", page.ContinuationToken);
        Assert.AreEqual("https://example/run/results?outcomes=Failed,Passed&$top=20&$skip=7&api-version=7.1", handler.Requests[0].RequestUri!.OriginalString);
        Assert.AreEqual("Basic", handler.Requests[0].Headers.Authorization!.Scheme);
        Assert.AreEqual("OnRva2Vu", handler.Requests[0].Headers.Authorization!.Parameter);
    }

    [TestMethod]
    [DataRow("Namespace.MyType.MyMethod (1)", "MyMethod (1)", DisplayName = "Data-row method history")]
    [DataRow("Namespace.MyType.MyMethod (1)", "Namespace.MyType.MyMethod(1)", DisplayName = "Qualified data-row method history")]
    [DataRow("Namespace.MyType.MyMethod (Custom scenario)", "Custom scenario", DisplayName = "Custom display-name method history")]
    [DataRow("Namespace.MyType.MyMethod (MyMethodology)", "MyMethodology", DisplayName = "Custom name sharing method prefix")]
    [DataRow("Namespace.MyType.MyMethod", "MyMethod", DisplayName = "Ordinary method history")]
    [DataRow("Display name (1)", "Display name (1)", DisplayName = "Display-only identity is preserved")]
    [DataRow("Namespace.MyType.MyMethod (1)", null, DisplayName = "Missing title preserves identity")]
    [DataRow("Namespace.MyType.MyMethod (1)", "OtherMethod (1)", DisplayName = "Unrelated title preserves identity")]
    [DataRow("Namespace.MyType.Verify (empty)", "Verify (empty)", DisplayName = "Parentheses in ordinary method identity")]
    [DataRow("Namespace.MyType.Verify (empty) (1)", "Verify (empty) (1)", DisplayName = "Parentheses in data-driven method identity")]
    public async Task GetResultsAsync_PreservesPublishedIdentityAndTitle(string automatedTestName, string? testCaseTitle)
    {
        string body = JsonSerializer.Serialize(new
        {
            value = new[] { new { automatedTestName, testCaseTitle, comment = "MTP.CanonicalTestName/1:26", outcome = "Passed", durationInMs = 12.5 } },
        });
        ScriptedHandler handler = new(() => Response(HttpStatusCode.OK, body));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        AzureDevOpsTestResultsPage page = await client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None);

        AzureDevOpsTestResult result = Assert.ContainsSingle(page.Results);
        Assert.AreEqual(automatedTestName, result.AutomatedTestName);
        Assert.AreEqual(testCaseTitle, result.TestCaseTitle);
        Assert.AreEqual("MTP.CanonicalTestName/1:26", result.Comment);
        Assert.AreEqual("Passed", result.Outcome);
        Assert.AreEqual(12.5, result.DurationMilliseconds);
    }

    [TestMethod]
    [DataRow("null", DisplayName = "Null result payload")]
    [DataRow("{}", DisplayName = "Missing result values")]
    public async Task GetResultsAsync_EmptyPayloadUsesEncodedContinuationInsteadOfSkip(string body)
    {
        ScriptedHandler handler = new(() => Response(HttpStatusCode.OK, body));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);
        AzureDevOpsTestResultsPage page = await client.GetResultsAsync(CreateQuery(), "https://example/run", 99, 3, "a+b", CancellationToken.None);

        Assert.IsEmpty(page.Results);
        Assert.IsNull(page.ContinuationToken);
        Assert.Contains("continuationToken=a%2Bb", handler.Requests[0].RequestUri!.Query);
        Assert.DoesNotContain("$skip", handler.Requests[0].RequestUri!.Query);
    }

    [TestMethod]
    [DataRow(408)]
    [DataRow(429)]
    [DataRow(500)]
    [DataRow(502)]
    [DataRow(503)]
    [DataRow(504)]
    public async Task GetResultsAsync_TransientStatusUsesExponentialDelayAndFreshRequest(int status)
    {
        ScriptedHandler handler = new(
            () => Response((HttpStatusCode)status, string.Empty),
            () => Response((HttpStatusCode)status, string.Empty),
            () => Response(HttpStatusCode.OK, """{"value":[]}"""));
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, new TestClock(), http);

        Assert.IsEmpty((await client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None)).Results);
        Assert.AreSequenceEqual([TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1000)], task.Delays);
        Assert.HasCount(3, handler.Requests);
        Assert.AreNotSame(handler.Requests[0], handler.Requests[1]);
    }

    [TestMethod]
    [DataRow(0, DisplayName = "Delta retry after")]
    [DataRow(1, DisplayName = "Future date retry after")]
    [DataRow(2, DisplayName = "Past date fallback")]
    public async Task GetResultsAsync_RetryAfterUsesClockAndFallsBackForPastDate(int kind)
    {
        TestClock clock = new();
        ScriptedHandler handler = new(
            () =>
            {
                HttpResponseMessage response = Response(HttpStatusCode.ServiceUnavailable, string.Empty);
                response.Headers.RetryAfter = kind == 0
                    ? new RetryConditionHeaderValue(TimeSpan.FromSeconds(3))
                    : new RetryConditionHeaderValue(clock.UtcNow.AddSeconds(kind == 1 ? 7 : -1));
                return response;
            },
            () => Response(HttpStatusCode.OK, """{"value":[]}"""));
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, clock, http);

        await client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None);
        Assert.AreEqual(kind == 0 ? TimeSpan.FromSeconds(3) : kind == 1 ? TimeSpan.FromSeconds(7) : TimeSpan.FromMilliseconds(500), Assert.ContainsSingle(task.Delays));
    }

    [TestMethod]
    public async Task GetResultsAsync_NetworkFailuresRetryThenPropagateOriginalException()
    {
        HttpRequestException failure = new("network unavailable");
        ScriptedHandler handler = new(() => throw failure, () => throw failure, () => throw failure);
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, new TestClock(), http);

        HttpRequestException actual = await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None));
        Assert.AreSame(failure, actual);
        Assert.HasCount(3, handler.Requests);
        Assert.AreSequenceEqual([TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1000)], task.Delays);
    }

    [TestMethod]
    public async Task GetResultsAsync_TimeoutExhaustionIsDistinctFromCallerCancellation()
    {
        ScriptedHandler handler = new(
            () => throw new OperationCanceledException(),
            () => throw new OperationCanceledException(),
            () => throw new OperationCanceledException());
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, new TestClock(), http);

        HttpRequestException error = await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None));
        Assert.AreEqual("Azure DevOps history request timed out.", error.Message);
        Assert.IsInstanceOfType<OperationCanceledException>(error.InnerException);
        Assert.HasCount(3, handler.Requests);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, cancellation.Token));
        Assert.HasCount(3, handler.Requests);
    }

    [TestMethod]
    public async Task GetResultsAsync_TerminalErrorUsesFallbackReasonAndTruncatesContentExactly()
    {
        string content = new('x', 501);
        ScriptedHandler handler = new(
            () => new HttpResponseMessage(HttpStatusCode.BadRequest) { ReasonPhrase = string.Empty, Content = new StringContent(content) },
            () => new HttpResponseMessage(HttpStatusCode.BadRequest) { ReasonPhrase = string.Empty, Content = new StringContent(content) },
            () => new HttpResponseMessage(HttpStatusCode.BadRequest) { ReasonPhrase = string.Empty, Content = new StringContent(content) });
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        HttpRequestException error = await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None));
        Assert.AreEqual("Azure DevOps history request failed with status code 400 (BadRequest). " + new string('x', 500), error.Message);
    }

    [TestMethod]
    public async Task GetRunsAsync_EmptyPageWithContinuationStopsAfterSingleRequest()
    {
        ScriptedHandler handler = new(() => WithContinuation(CreateRunsResponse(), "more"));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        Assert.IsEmpty(await client.GetRunsAsync(CreateQuery(), 10, CancellationToken.None));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task GetRunsAsync_StopsInsidePageWhenMaximumIsReached()
    {
        ScriptedHandler handler = new(() => WithContinuation(CreateRunsResponse("https://example/run/1", "https://example/run/2", "https://example/run/3"), "more"));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(CreateQuery(), 2, CancellationToken.None);

        Assert.AreSequenceEqual(["https://example/run/1", "https://example/run/2"], runs.Select(run => run.Url));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task GetRunsAsync_ShortPageWithoutContinuationStopsWithoutSkipRequest()
    {
        ScriptedHandler handler = new(() => CreateRunsResponse("https://example/run/1", "https://example/run/2", "https://example/run/3"));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(CreateQuery(), 10, CancellationToken.None);

        Assert.AreSequenceEqual(["https://example/run/1", "https://example/run/2", "https://example/run/3"], runs.Select(run => run.Url));
        Assert.HasCount(1, handler.Requests);
    }

    [TestMethod]
    public async Task GetRunsAsync_FullPageIgnoringSkipStopsOnceNoNewRunIsReturned()
    {
        string[] runUrls = [.. Enumerable.Range(1, 100).Select(static i => $"https://example/run/{i}")];
        ScriptedHandler handler = new(
            () => CreateRunsResponse(runUrls),
            () => CreateRunsResponse(runUrls),
            () => CreateRunsResponse(runUrls));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(CreateQuery(), 300, CancellationToken.None);

        Assert.AreSequenceEqual(runUrls, runs.Select(run => run.Url));
        Assert.HasCount(2, handler.Requests);
        Assert.AreEqual("100", GetQueryParameter(handler.Requests[1], "$skip"));
    }

    [TestMethod]
    public async Task GetRunsAsync_FullPageWithoutContinuationAfterContinuationStops()
    {
        ScriptedHandler handler = new(
            () => WithContinuation(CreateRunsResponse("https://example/run/0"), "next"),
            () => CreateRunsResponse(Enumerable.Range(1, 200).Select(static i => $"https://example/run/{i}").ToArray()));
        using HttpClient http = new(handler);
        AzureDevOpsHistoryClient client = new(new TestTask(), new TestClock(), http);

        IReadOnlyList<AzureDevOpsTestRun> runs = await client.GetRunsAsync(CreateQuery(), 300, CancellationToken.None);

        Assert.HasCount(201, runs);
        Assert.AreEqual("https://example/run/200", runs[200].Url);
        Assert.HasCount(2, handler.Requests);
        Assert.Contains("continuationToken=next", handler.Requests[1].RequestUri!.Query);
    }

    [TestMethod]
    public void CreateRunsRequestUri_SkipFormMatchesAzureDevOpsContract()
        => Assert.AreEqual(
            "https://dev.azure.com/example/testfx/_apis/test/Runs?minLastUpdatedDate=2025-05-09T00%3A00%3A00.0000000%2B00%3A00&maxLastUpdatedDate=2025-05-16T00%3A00%3A00.0000000%2B00%3A00&definitions=123&automated=true&$top=50&$skip=25&api-version=7.1",
            AzureDevOpsHistoryClient.CreateRunsRequestUri(CreateQuery(), 25, 50));

    [TestMethod]
    public void CreateRunsRequestUri_ContinuationFormAddsMissingSlashAndEscapesValues()
    {
        AzureDevOpsHistoryQuery query = new("https://dev.azure.com/example", "my project", "token", "1 2", new DateTimeOffset(2025, 05, 01, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2025, 05, 16, 0, 0, 0, TimeSpan.Zero));

        Assert.AreEqual(
            "https://dev.azure.com/example/my%20project/_apis/test/Runs?minLastUpdatedDate=2025-05-01T00%3A00%3A00.0000000%2B00%3A00&maxLastUpdatedDate=2025-05-16T00%3A00%3A00.0000000%2B00%3A00&definitions=1%202&automated=true&$top=7&continuationToken=a%26b&api-version=7.1",
            AzureDevOpsHistoryClient.CreateRunsRequestUri(query, 3, 7, "a&b"));
    }

    [TestMethod]
    [DataRow(400, "Bad Request", DisplayName = "Bad request is terminal")]
    [DataRow(401, "Unauthorized", DisplayName = "Unauthorized is terminal")]
    [DataRow(403, "Forbidden", DisplayName = "Forbidden is terminal")]
    [DataRow(404, "Not Found", DisplayName = "Not found is terminal")]
    public async Task GetResultsAsync_NonTransientStatusFailsWithoutRetry(int status, string reason)
    {
        ScriptedHandler handler = new(
            () => new HttpResponseMessage((HttpStatusCode)status) { ReasonPhrase = reason, Content = new StringContent(string.Empty) },
            () => Response(HttpStatusCode.OK, """{"value":[]}"""));
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, new TestClock(), http);

        HttpRequestException error = await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None));
        Assert.AreEqual($"Azure DevOps history request failed with status code {status} ({reason}).", error.Message);
        Assert.HasCount(1, handler.Requests);
        Assert.IsEmpty(task.Delays);
    }

    [TestMethod]
    public async Task GetResultsAsync_TransientStatusExhaustionFailsAfterThirdAttempt()
    {
        ScriptedHandler handler = new(
            () => Response(HttpStatusCode.ServiceUnavailable, string.Empty),
            () => Response(HttpStatusCode.ServiceUnavailable, string.Empty),
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { ReasonPhrase = "Throttled by policy", Content = new StringContent("retry later") },
            () => Response(HttpStatusCode.OK, """{"value":[]}"""));
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, new TestClock(), http);

        HttpRequestException error = await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None));
        Assert.AreEqual("Azure DevOps history request failed with status code 503 (Throttled by policy). retry later", error.Message);
        Assert.HasCount(3, handler.Requests);
        Assert.AreSequenceEqual([TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1000)], task.Delays);
    }

    [TestMethod]
    public async Task GetResultsAsync_RetryAfterDateEqualToNowFallsBackToBaseDelay()
    {
        TestClock clock = new();
        ScriptedHandler handler = new(
            () =>
            {
                HttpResponseMessage response = Response(HttpStatusCode.ServiceUnavailable, string.Empty);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(clock.UtcNow);
                return response;
            },
            () => Response(HttpStatusCode.OK, """{"value":[]}"""));
        using HttpClient http = new(handler);
        TestTask task = new();
        AzureDevOpsHistoryClient client = new(task, clock, http);

        await client.GetResultsAsync(CreateQuery(), "https://example/run", 0, 10, null, CancellationToken.None);

        Assert.AreEqual(TimeSpan.FromMilliseconds(500), Assert.ContainsSingle(task.Delays));
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body) };

    private static HttpResponseMessage WithContinuation(HttpResponseMessage response, string token)
    {
        response.Headers.Add("x-ms-continuationtoken", token);
        return response;
    }

    // NOTE: The window fits in a single Azure DevOps runs query (at most 7 days), so each page maps to one request.
    private static AzureDevOpsHistoryQuery CreateQuery()
        => new("https://dev.azure.com/example/", "testfx", "token", "123", new DateTimeOffset(2025, 05, 09, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2025, 05, 16, 0, 0, 0, TimeSpan.Zero));

    private static string GetQueryParameter(HttpRequestMessage request, string name)
        => Uri.UnescapeDataString(request.RequestUri!.Query.TrimStart('?').Split('&').Single(parameter => parameter.StartsWith(name + "=", StringComparison.Ordinal)).Substring(name.Length + 1));

    private static HttpResponseMessage CreateRunsResponse(params string[] runUrls)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent($"{{\"value\":[{string.Join(",", runUrls.Select(static runUrl => $"{{\"url\":\"{runUrl}\"}}"))}]}}"),
        };

    private sealed class RecordingHttpMessageHandler(Queue<HttpResponseMessage> responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = responses;

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_responses.Dequeue());
        }
    }

    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; } = new(2025, 05, 16, 12, 00, 00, TimeSpan.Zero);
    }

    private sealed class TestTask : ITask
    {
        public List<TimeSpan> Delays { get; } = [];

        public Task Delay(int millisecondDelay)
            => Task.CompletedTask;

        public Task Delay(TimeSpan timeSpan, CancellationToken cancellationToken)
        {
            Delays.Add(timeSpan);
            return Task.CompletedTask;
        }

        public Task Run(Action action)
        {
            action();
            return Task.CompletedTask;
        }

        public Task Run(Func<Task> function, CancellationToken cancellationToken)
            => function();

        public Task<T> Run<T>(Func<Task<T>?> function, CancellationToken cancellationToken)
            => function()!;

        public Task RunLongRunning(Func<Task> action, string name, CancellationToken cancellationToken)
            => action();

        public Task WhenAll(params Task[] tasks)
            => Task.WhenAll(tasks);
    }

    private sealed class ScriptedHandler(params Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpResponseMessage>> _responses = new(responses);

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_responses.Dequeue()());
        }
    }
}
