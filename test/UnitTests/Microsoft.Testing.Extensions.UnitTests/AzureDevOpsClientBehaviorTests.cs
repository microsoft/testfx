// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;

using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Extensions.UnitTests.Helpers;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class AzureDevOpsClientBehaviorTests
{
    [TestMethod]
    public async Task UpdateRun_UsesEscapedUriAuthenticationAndPatchPayload()
    {
        using var fixture = new CiReporterFixture();
        using var handler = new Handler(_ => ReplyAsync(HttpStatusCode.OK, "{}"));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);
        AzureDevOpsPublishConfiguration configuration = fixture.PublishConfiguration() with { Project = "Team A/B", AccessToken = "literal-token" };

        await client.UpdateTestRunStateAsync(configuration, 73, "Completed", CancellationToken.None);
        var recovered = new AzureDevOpsTestCaseResult("Tests.Recovered", "tests.dll", "recovered row", "Passed", 12, null, null, null, null) { Id = 91 };
        await client.UpdateTestResultsAsync(configuration, 73, [recovered], CancellationToken.None);

        Assert.HasCount(2, handler.Requests);
        Request request = handler.Requests[0];
        Assert.AreEqual("PATCH", request.Method);
        Assert.AreEqual("https://ci.invalid/org/Team%20A%2FB/_apis/test/runs/73?api-version=7.1", request.Uri);
        Assert.AreEqual("Basic", request.AuthenticationScheme);
        Assert.AreEqual(":literal-token", Encoding.UTF8.GetString(Convert.FromBase64String(request.Authentication!)));
        Assert.AreEqual("{\"state\":\"Completed\"}", request.Body);
        Assert.AreEqual("application/json; api-version=7.1", request.Accept);
        Assert.IsTrue(request.Token.CanBeCanceled);
        Assert.AreEqual("PATCH", handler.Requests[1].Method);
        Assert.AreEqual("https://ci.invalid/org/Team%20A%2FB/_apis/test/runs/73/results?api-version=7.1", handler.Requests[1].Uri);
        using var resultPayload = JsonDocument.Parse(handler.Requests[1].Body);
        JsonElement row = resultPayload.RootElement[0];
        Assert.AreEqual(91, row.GetProperty("id").GetInt32());
        Assert.AreEqual("Passed", row.GetProperty("outcome").GetString());
        Assert.AreEqual(JsonValueKind.Null, row.GetProperty("errorMessage").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, row.GetProperty("stackTrace").ValueKind);
        Assert.IsEmpty(fixture.Delays);
    }

    [TestMethod]
    public async Task TestPlanClient_MapsSelectionAndPointResultOperationsToAzureDevOpsProtocol()
    {
        using var fixture = new CiReporterFixture();
        string[] responses =
        [
            """{"value":[{"id":7}]}""",
            """{"value":[{"workItem":{"id":12,"name":"Plan case","workItemFields":[{"Microsoft.VSTS.TCM.AutomationStatus":"Automated"},{"Microsoft.VSTS.TCM.AutomatedTestName":"Tests.Selected"},{"Microsoft.VSTS.TCM.AutomatedTestStorage":"tests.dll"},{"Microsoft.VSTS.TCM.AutomatedTestId":"0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10"}]},"pointAssignments":[{"id":31,"configurationId":4}]}]}""",
            """{"id":73,"plan":{"id":"55"}}""",
            """{"value":[{"id":101,"testPoint":{"id":31},"testCase":{"id":12},"testCaseRevision":2,"testCaseTitle":"Plan case"}]}""",
            "{}",
            "{}",
        ];
        int responseIndex = 0;
        using var handler = new Handler(_ => ReplyAsync(HttpStatusCode.OK, responses[responseIndex++]));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);
        AzureDevOpsPublishConfiguration configuration = fixture.PublishConfiguration() with
        {
            Project = "Team A/B",
            PipelineReference = new AzureDevOpsPipelineReference("Build", 2, "RunTests", 3, "Test_Linux", 4),
        };
        DateTimeOffset sessionStart = CiReporterFixture.Epoch.AddMinutes(-20);

        IReadOnlyList<int> suiteIds = await client.GetTestSuiteIdsAsync(configuration, 55, CancellationToken.None);
        IReadOnlyList<AzureDevOpsPlanTestCase> testCases = await client.GetSuiteTestCasesAsync(configuration, 55, 7, CancellationToken.None);
        int runId = await client.CreateTestPlanRunAsync(configuration, 55, [31], sessionStart, CancellationToken.None);
        IReadOnlyList<AzureDevOpsPlanRunResult> runResults = await client.GetTestRunResultsAsync(configuration, runId, CancellationToken.None);
        AzureDevOpsPlanRunResult runResult = Assert.ContainsSingle(runResults);
        var update = new AzureDevOpsPlanResultUpdate(
            runResult,
            AzureDevOpsLivePublishingConstants.FailedTestOutcome,
            123,
            "assertion failed",
            "call stack",
            "Tests.Selected",
            "tests.dll",
            "0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10");
        await client.UpdateTestPlanResultsAsync(configuration, runId, [update], CancellationToken.None);
        await client.UpdateTestRunStateAsync(configuration, runId, AzureDevOpsLivePublishingConstants.CompletedTestRunState, CancellationToken.None);

        Assert.AreSequenceEqual(new[] { 7 }, suiteIds);
        AzureDevOpsPlanTestCase testCase = Assert.ContainsSingle(testCases);
        Assert.AreEqual(12, testCase.TestCaseId);
        Assert.AreEqual("Plan case", testCase.Title);
        Assert.AreEqual("Automated", testCase.AutomationStatus);
        Assert.AreEqual("Tests.Selected", testCase.AutomatedTestName);
        Assert.AreEqual("tests.dll", testCase.AutomatedTestStorage);
        Assert.AreEqual("0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10", testCase.AutomatedTestId);
        Assert.AreSequenceEqual(new[] { new AzureDevOpsPlanPointAssignment(31, 4) }, testCase.PointAssignments);
        Assert.AreEqual(73, runId);
        Assert.AreEqual(new AzureDevOpsPlanRunResult(101, 31, 12, 2, "Plan case"), runResult);
        Assert.HasCount(6, handler.Requests);
        Assert.AreSequenceEqual(["GET", "GET", "POST", "GET", "PATCH", "PATCH"], handler.Requests.Select(static request => request.Method).ToArray());
        Assert.AreSequenceEqual(
            [
                "https://ci.invalid/org/Team%20A%2FB/_apis/testplan/Plans/55/Suites?api-version=7.1",
                "https://ci.invalid/org/Team%20A%2FB/_apis/testplan/Plans/55/Suites/7/TestCase?api-version=7.1",
                "https://ci.invalid/org/Team%20A%2FB/_apis/test/runs?api-version=7.1",
                "https://ci.invalid/org/Team%20A%2FB/_apis/test/runs/73/results?$skip=0&$top=1000&api-version=7.1",
                "https://ci.invalid/org/Team%20A%2FB/_apis/test/runs/73/results?api-version=7.1",
                "https://ci.invalid/org/Team%20A%2FB/_apis/test/runs/73?api-version=7.1",
            ],
            handler.Requests.Select(static request => request.Uri).ToArray());

        using var createPayload = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.AreEqual("55", createPayload.RootElement.GetProperty("plan").GetProperty("id").GetString());
        Assert.AreSequenceEqual(new[] { 31 }, createPayload.RootElement.GetProperty("pointIds").EnumerateArray().Select(static pointId => pointId.GetInt32()).ToArray());
        Assert.AreEqual(123, createPayload.RootElement.GetProperty("build").GetProperty("id").GetInt32());
        Assert.AreEqual(AzureDevOpsLivePublishingConstants.InProgressTestRunState, createPayload.RootElement.GetProperty("state").GetString());
        Assert.AreEqual(sessionStart, createPayload.RootElement.GetProperty("startedDate").GetDateTimeOffset());
        Assert.IsTrue(createPayload.RootElement.TryGetProperty("pipelineReference", out JsonElement pipeline));
        Assert.AreEqual(123, pipeline.GetProperty("pipelineId").GetInt32());
        Assert.AreEqual("Build", pipeline.GetProperty("stageReference").GetProperty("stageName").GetString());
        Assert.AreEqual(2, pipeline.GetProperty("stageReference").GetProperty("attempt").GetInt32());
        Assert.AreEqual("RunTests", pipeline.GetProperty("phaseReference").GetProperty("phaseName").GetString());
        Assert.AreEqual(3, pipeline.GetProperty("phaseReference").GetProperty("attempt").GetInt32());
        Assert.AreEqual("Test_Linux", pipeline.GetProperty("jobReference").GetProperty("jobName").GetString());
        Assert.AreEqual(4, pipeline.GetProperty("jobReference").GetProperty("attempt").GetInt32());

        using var updatePayload = JsonDocument.Parse(handler.Requests[4].Body);
        JsonElement resultUpdate = updatePayload.RootElement[0];
        Assert.AreEqual(101, resultUpdate.GetProperty("id").GetInt32());
        Assert.AreEqual("31", resultUpdate.GetProperty("testPoint").GetProperty("id").GetString());
        Assert.AreEqual("12", resultUpdate.GetProperty("testCase").GetProperty("id").GetString());
        Assert.AreEqual(2, resultUpdate.GetProperty("testCaseRevision").GetInt32());
        Assert.AreEqual("Completed", resultUpdate.GetProperty("state").GetString());
        Assert.AreEqual(AzureDevOpsLivePublishingConstants.FailedTestOutcome, resultUpdate.GetProperty("outcome").GetString());
        Assert.AreEqual(123, resultUpdate.GetProperty("durationInMs").GetInt64());
        Assert.AreEqual("assertion failed", resultUpdate.GetProperty("errorMessage").GetString());
        Assert.AreEqual("call stack", resultUpdate.GetProperty("stackTrace").GetString());
        Assert.AreEqual("Tests.Selected", resultUpdate.GetProperty("automatedTestName").GetString());
        Assert.AreEqual("tests.dll", resultUpdate.GetProperty("automatedTestStorage").GetString());
        Assert.AreEqual("0b0c3c1e-0e0e-4c3a-8a4d-6e1d1c3b8f10", resultUpdate.GetProperty("automatedTestId").GetString());
        Assert.AreEqual("{\"state\":\"Completed\"}", handler.Requests[5].Body);
    }

    [TestMethod]
    public async Task CreateTestPlanRun_OmitsPipelineReferenceWhenUnavailable()
    {
        using var fixture = new CiReporterFixture();
        using var handler = new Handler(_ => ReplyAsync(HttpStatusCode.OK, """{"id":73,"plan":{"id":"55"}}"""));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        await client.CreateTestPlanRunAsync(fixture.PublishConfiguration(), 55, [31], CiReporterFixture.Epoch, CancellationToken.None);

        using var payload = JsonDocument.Parse(Assert.ContainsSingle(handler.Requests).Body);
        Assert.IsFalse(payload.RootElement.TryGetProperty("pipelineReference", out _));
    }

    [TestMethod]
    public async Task UpdateRun_RetriesCompletionPatchAfterTransientFailure()
    {
        using var fixture = new CiReporterFixture();
        var resumeRetry = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Delay = (_, _) => resumeRetry.Task;
        int attempts = 0;
        using var handler = new Handler(_ => ReplyAsync(++attempts == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, "{}"));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        Task update = client.UpdateTestRunStateAsync(fixture.PublishConfiguration(), 73, "Completed", CancellationToken.None);
        // Let the retry clone the request only after UpdateTestRunStateAsync has returned to its caller.
        resumeRetry.SetResult(true);
        await update;

        Assert.HasCount(2, handler.Requests);
        Request retry = handler.Requests[1];
        Assert.AreEqual("PATCH", retry.Method);
        Assert.AreEqual("https://ci.invalid/org/project/_apis/test/runs/73?api-version=7.1", retry.Uri);
        Assert.AreEqual("{\"state\":\"Completed\"}", retry.Body);
    }

    [TestMethod]
    [DataRow(0, DisplayName = "Attachment_Run")]
    [DataRow(1, DisplayName = "Attachment_Result")]
    [DataRow(2, DisplayName = "Attachment_SubResult")]
    public async Task Attachment_UsesCorrectEndpointAndLiteralUtf8Payload(int scope)
    {
        using var fixture = new CiReporterFixture();
        using var handler = new Handler(_ => ReplyAsync(HttpStatusCode.OK, "{}"));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);
        var attachment = AzureDevOpsTestResultAttachment.FromString("alpha\nβ😀", "console.log", "ConsoleLog", "owned comment");

        if (scope == 0)
        {
            await client.UploadTestRunAttachmentAsync(fixture.PublishConfiguration(), 73, attachment, CancellationToken.None);
        }
        else
        {
            await client.UploadTestResultAttachmentAsync(fixture.PublishConfiguration(), 73, 91, scope == 2 ? 104 : null, attachment, CancellationToken.None);
        }

        Request request = Assert.ContainsSingle(handler.Requests);
        Assert.AreEqual("POST", request.Method);
        Assert.AreEqual(
            scope switch
            {
                0 => "https://ci.invalid/org/project/_apis/test/runs/73/attachments?api-version=7.1",
                1 => "https://ci.invalid/org/project/_apis/test/runs/73/results/91/attachments?api-version=7.1",
                _ => "https://ci.invalid/org/project/_apis/test/runs/73/results/91/attachments?testSubResultId=104&api-version=7.1",
            }, request.Uri);
        using var payload = JsonDocument.Parse(request.Body);
        Assert.AreEqual("console.log", payload.RootElement.GetProperty("fileName").GetString());
        Assert.AreEqual("ConsoleLog", payload.RootElement.GetProperty("attachmentType").GetString());
        Assert.AreEqual("owned comment", payload.RootElement.GetProperty("comment").GetString());
        Assert.AreSequenceEqual(Encoding.UTF8.GetBytes("alpha\nβ😀"), Convert.FromBase64String(payload.RootElement.GetProperty("stream").GetString()!));
    }

    [TestMethod]
    [DataRow(401, DisplayName = "Request_Unauthorized")]
    [DataRow(302, DisplayName = "Request_RedirectedAuthentication")]
    [DataRow(0, DisplayName = "Request_OpaqueRedirect")]
    [DataRow(400, DisplayName = "Request_PermanentHttpFailure")]
    [DataRow(200, DisplayName = "Request_UnexpectedHtml")]
    public async Task Request_PermanentFailuresAreNotRetried(int status)
    {
        using var fixture = new CiReporterFixture();
        using var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent("failure details", Encoding.UTF8, status == 200 ? "text/html" : "application/json"),
            };
            if (status == 0)
            {
                response.ReasonPhrase = "opaqueredirect";
            }

            return Task.FromResult(response);
        });
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        InvalidOperationException error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => client.CreateTestRunAsync(fixture.PublishConfiguration(), CancellationToken.None));

        string expected = status switch
        {
            0 => string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsLivePublishingAuthenticationFailure, "opaqueredirect"),
            401 or 302 => string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsLivePublishingAuthenticationFailure, status.ToString(CultureInfo.InvariantCulture)),
            200 => string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsLivePublishingUnexpectedContentType, 200, "text/html; charset=utf-8"),
            _ => string.Format(CultureInfo.InvariantCulture, AzureDevOpsResources.AzureDevOpsLivePublishingHttpError, status, "failure details"),
        };
        Assert.AreEqual(expected, error.Message);
        Assert.HasCount(1, handler.Requests);
        Assert.IsEmpty(fixture.Delays);
    }

    [TestMethod]
    [DataRow(0, DisplayName = "Request_TransientHttpException")]
    [DataRow(1, DisplayName = "Request_TransientIoException")]
    [DataRow(2, DisplayName = "Request_TransientSocketException")]
    [DataRow(3, DisplayName = "Request_InternalCancellation")]
    public async Task Request_TransientFailuresUseBoundedBackoffAndStablePayload(int failure)
    {
        using var fixture = new CiReporterFixture();
        fixture.Delay = (_, _) => Task.CompletedTask;
        Exception original = failure switch
        {
            0 => new HttpRequestException("transport unavailable"),
            1 => new IOException("transport unavailable"),
            2 => new SocketException((int)SocketError.ConnectionReset),
            _ => new TaskCanceledException("internal attempt timeout"),
        };
        using var handler = new Handler(_ => Task.FromException<HttpResponseMessage>(original));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        Exception error = await Assert.ThrowsAsync<Exception>(() => client.CreateTestRunAsync(fixture.PublishConfiguration(), CancellationToken.None));

        if (failure == 3)
        {
            Assert.IsInstanceOfType<InvalidOperationException>(error);
            Assert.AreEqual(AzureDevOpsResources.AzureDevOpsLivePublishingRequestFailed, error.Message);
            Assert.IsInstanceOfType<OperationCanceledException>(error.InnerException);
        }
        else
        {
            Assert.AreSame(original, error);
        }

        Assert.HasCount(3, handler.Requests);
        Assert.AreSequenceEqual([TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)], fixture.Delays);
        Assert.HasCount(1, handler.Requests.Select(request => request.Body).Distinct(StringComparer.Ordinal));
        using var payload = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.AreEqual("Owned run", payload.RootElement.GetProperty("name").GetString());
        Assert.AreEqual(123, payload.RootElement.GetProperty("build").GetProperty("id").GetInt32());
        Assert.AreEqual(CiReporterFixture.Epoch, payload.RootElement.GetProperty("startedDate").GetDateTimeOffset());
    }

    [TestMethod]
    [DataRow(0, 4000, DisplayName = "RetryAfter_PositiveDelta")]
    [DataRow(1, 3000, DisplayName = "RetryAfter_FutureDate")]
    [DataRow(2, 500, DisplayName = "RetryAfter_ExpiredDate")]
    [DataRow(3, 500, DisplayName = "RetryAfter_ZeroDelta")]
    [DataRow(4, 500, DisplayName = "RetryAfter_AbsentHeader")]
    public async Task Request_RetryAfterUsesClockOrExponentialFallback(int header, int expectedMilliseconds)
    {
        using var fixture = new CiReporterFixture();
        fixture.Delay = (_, _) => Task.CompletedTask;
        int calls = 0;
        using var handler = new Handler(_ =>
        {
            if (++calls > 1)
            {
                return ReplyAsync(HttpStatusCode.OK, "{\"id\":93}");
            }

            var response = new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent("{}") };
            response.Headers.RetryAfter = header switch
            {
                0 => new RetryConditionHeaderValue(TimeSpan.FromSeconds(4)),
                1 => new RetryConditionHeaderValue(CiReporterFixture.Epoch.AddSeconds(3)),
                2 => new RetryConditionHeaderValue(CiReporterFixture.Epoch.AddSeconds(-1)),
                3 => new RetryConditionHeaderValue(TimeSpan.Zero),
                _ => null,
            };
            return Task.FromResult(response);
        });
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        int id = await client.CreateTestRunAsync(fixture.PublishConfiguration(), CancellationToken.None);

        Assert.AreEqual(93, id);
        Assert.HasCount(2, handler.Requests);
        Assert.AreEqual(TimeSpan.FromMilliseconds(expectedMilliseconds), Assert.ContainsSingle(fixture.Delays));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "AcceptedHtml_NoLogger")]
    [DataRow(true, DisplayName = "AcceptedHtml_ThrowingLogger")]
    public async Task Publish_AcceptedHtmlAndFailingDiagnosticsNeverRetry(bool throwingLogger)
    {
        using var fixture = new CiReporterFixture();
        fixture.LogError = new IOException("diagnostic failed");
        using var handler = new Handler(_ => ReplyAsync(HttpStatusCode.OK, "<html>accepted</html>", "text/html"));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object, throwingLogger ? fixture.Logger.Object : null);
        var result = new AzureDevOpsTestCaseResult("Tests.Accepted", "tests.dll", "accepted row", "Passed", 17, null, null, null, null);

        IReadOnlyList<AzureDevOpsPublishedTestResult>? response = await client.PublishTestResultsWithSubResultsAsync(fixture.PublishConfiguration(), 73, [result], CancellationToken.None);

        Assert.IsNull(response);
        Assert.HasCount(1, handler.Requests);
        Assert.IsEmpty(fixture.Delays);
        Assert.HasCount(throwingLogger ? 1 : 0, fixture.Logs);
        if (throwingLogger)
        {
            Assert.Contains("text/html", fixture.LogText);
        }
    }

    [TestMethod]
    public async Task Request_UserCancellationDoesNotBecomeInternalTimeout()
    {
        using var fixture = new CiReporterFixture();
        using var cancellation = new CancellationTokenSource();
        using var handler = new Handler(async token =>
        {
            cancellation.Cancel();
            return await Task.FromException<HttpResponseMessage>(new OperationCanceledException(token));
        });
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => client.CreateTestRunAsync(fixture.PublishConfiguration(), cancellation.Token));

        Assert.IsTrue(cancellation.IsCancellationRequested);
        Assert.IsTrue(Assert.ContainsSingle(handler.Requests).Token.IsCancellationRequested);
        Assert.IsEmpty(fixture.Delays);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Request_DisposesIgnoredResponse(bool attachment)
    {
        using var fixture = new CiReporterFixture();
        var content = new TrackingContent();
        using var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        if (attachment)
        {
            var value = AzureDevOpsTestResultAttachment.FromString("body", "log.txt", "ConsoleLog", "comment");
            await client.UploadTestRunAttachmentAsync(fixture.PublishConfiguration(), 73, value, CancellationToken.None);
        }
        else
        {
            await client.UpdateTestRunStateAsync(fixture.PublishConfiguration(), 73, "Completed", CancellationToken.None);
        }

        Assert.IsTrue(content.IsDisposed);
        Assert.HasCount(1, handler.Requests);
    }

#if NETCOREAPP
    [TestMethod]
    public async Task Request_UserCancellationDuringResponseBodyIsPropagated()
    {
        using var fixture = new CiReporterFixture();
        using var cancellation = new CancellationTokenSource();
        var content = new CancelDuringReadContent(cancellation);
        using var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        using var http = new HttpClient(handler);
        var client = new AzureDevOpsTestResultsClient(http, fixture.TaskService.Object, fixture.Clock.Object);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => client.CreateTestRunAsync(fixture.PublishConfiguration(), cancellation.Token));

        Assert.IsTrue(content.ReadStarted);
        Assert.IsTrue(content.IsDisposed);
        Assert.HasCount(1, handler.Requests);
        Assert.IsEmpty(fixture.Delays);
    }

    private sealed class CancelDuringReadContent(CancellationTokenSource cancellation) : HttpContent
    {
        public bool ReadStarted { get; private set; }

        public bool IsDisposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => throw new NotSupportedException();

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            ReadStarted = true;
            cancellation.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
#endif

    private sealed class TrackingContent : StringContent
    {
        public TrackingContent()
            : base("{}")
        {
        }

        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    private static Task<HttpResponseMessage> ReplyAsync(HttpStatusCode status, string body, string mediaType = "application/json")
        => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) });

    private sealed record Request(string Method, string Uri, string Body, string? AuthenticationScheme, string? Authentication, string Accept, CancellationToken Token);

    private sealed class Handler(Func<CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public List<Request> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
#if NETCOREAPP
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
#else
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync();
#endif
            Requests.Add(new(request.Method.Method, request.RequestUri!.AbsoluteUri, body, request.Headers.Authorization?.Scheme, request.Headers.Authorization?.Parameter, request.Headers.Accept.ToString(), cancellationToken));
            return await send(cancellationToken);
        }
    }
}
