// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Testing.Extensions.AzureDevOpsReport.Resources;
using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

internal sealed partial class AzureDevOpsTestResultsClient : IAzureDevOpsTestPlanClient
{
    private const string ContinuationTokenHeaderName = "x-ms-continuationtoken";
    private const string AutomationStatusField = "Microsoft.VSTS.TCM.AutomationStatus";
    private const string AutomatedTestNameField = "Microsoft.VSTS.TCM.AutomatedTestName";
    private const string AutomatedTestStorageField = "Microsoft.VSTS.TCM.AutomatedTestStorage";
    private const string AutomatedTestIdField = "Microsoft.VSTS.TCM.AutomatedTestId";

    public async Task<IReadOnlyList<int>> GetTestSuiteIdsAsync(AzureDevOpsPublishConfiguration configuration, int planId, CancellationToken cancellationToken)
    {
        List<int> suiteIds = [];
        foreach (JsonElement suite in await GetPagedValuesAsync(configuration, BuildTestSuitesUri(configuration.CollectionUri, configuration.Project, planId), cancellationToken).ConfigureAwait(false))
        {
            suiteIds.Add(GetRequiredInt32(suite, "id"));
        }

        return suiteIds;
    }

    public async Task<IReadOnlyList<AzureDevOpsPlanTestCase>> GetSuiteTestCasesAsync(AzureDevOpsPublishConfiguration configuration, int planId, int suiteId, CancellationToken cancellationToken)
    {
        List<AzureDevOpsPlanTestCase> testCases = [];
        foreach (JsonElement testCase in await GetPagedValuesAsync(configuration, BuildSuiteTestCasesUri(configuration.CollectionUri, configuration.Project, planId, suiteId), cancellationToken).ConfigureAwait(false))
        {
            JsonElement workItem = GetRequiredProperty(testCase, "workItem");
            Dictionary<string, string?> fields = ReadWorkItemFields(workItem);
            List<AzureDevOpsPlanPointAssignment> pointAssignments = [];
            if (testCase.TryGetProperty("pointAssignments", out JsonElement assignments) && assignments.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement assignment in assignments.EnumerateArray())
                {
                    pointAssignments.Add(new AzureDevOpsPlanPointAssignment(GetRequiredInt32(assignment, "id"), GetRequiredInt32(assignment, "configurationId")));
                }
            }

            testCases.Add(new AzureDevOpsPlanTestCase(
                GetRequiredInt32(workItem, "id"),
                workItem.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null,
                fields.TryGetValue(AutomationStatusField, out string? automationStatus) ? automationStatus : null,
                fields.TryGetValue(AutomatedTestNameField, out string? automatedTestName) ? automatedTestName : null,
                fields.TryGetValue(AutomatedTestStorageField, out string? automatedTestStorage) ? automatedTestStorage : null,
                fields.TryGetValue(AutomatedTestIdField, out string? automatedTestId) ? automatedTestId : null,
                pointAssignments));
        }

        return testCases;
    }

    public async Task<int> CreateTestPlanRunAsync(AzureDevOpsPublishConfiguration configuration, int planId, IReadOnlyList<int> pointIds, DateTimeOffset startedDate, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = CreateRequest(
            HttpMethod.Post,
            BuildRunsUri(configuration.CollectionUri, configuration.Project),
            configuration.AccessToken,
            new CreateTestPlanRunRequest(
                configuration.RunName,
                true,
                new ShallowReference(planId.ToString(CultureInfo.InvariantCulture)),
                [.. pointIds],
                new BuildReference(configuration.BuildId),
                AzureDevOpsLivePublishingConstants.InProgressTestRunState,
                startedDate,
                BuildPipelineReference(configuration)));

        using JsonDocument document = await SendForDocumentAsync(request, cancellationToken).ConfigureAwait(false);
        JsonElement root = document.RootElement;
        int runId = GetRequiredInt32(root, "id");

        // A run that is not linked to the plan would not update the plan's points; fail rather than report success.
        return root.TryGetProperty("plan", out JsonElement plan) && TryGetInt32(plan, "id", out int linkedPlanId) && linkedPlanId == planId && runId > 0
            ? runId
            : throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsLivePublishingInvalidResponse);
    }

    public async Task<IReadOnlyList<AzureDevOpsPlanRunResult>> GetTestRunResultsAsync(AzureDevOpsPublishConfiguration configuration, int runId, CancellationToken cancellationToken)
    {
        const int PageSize = 1000;
        List<AzureDevOpsPlanRunResult> results = [];
        while (true)
        {
            using HttpRequestMessage request = CreateRequest(HttpMethod.Get, BuildResultsPageUri(configuration.CollectionUri, configuration.Project, runId, results.Count, PageSize), configuration.AccessToken);
            using JsonDocument document = await SendForDocumentAsync(request, cancellationToken).ConfigureAwait(false);

            int pageCount = 0;
            foreach (JsonElement result in GetRequiredProperty(document.RootElement, "value").EnumerateArray())
            {
                pageCount++;
                results.Add(new AzureDevOpsPlanRunResult(
                    GetRequiredInt32(result, "id"),
                    GetRequiredInt32(GetRequiredProperty(result, "testPoint"), "id"),
                    GetRequiredInt32(GetRequiredProperty(result, "testCase"), "id"),
                    TryGetInt32(result, "testCaseRevision", out int revision) ? revision : 0,
                    result.TryGetProperty("testCaseTitle", out JsonElement title) && title.ValueKind == JsonValueKind.String ? title.GetString() : null));
            }

            if (pageCount < PageSize)
            {
                return results;
            }
        }
    }

    public async Task UpdateTestPlanResultsAsync(AzureDevOpsPublishConfiguration configuration, int runId, IReadOnlyList<AzureDevOpsPlanResultUpdate> results, CancellationToken cancellationToken)
    {
        UpdateTestPlanResultRequest[] payload =
        [
            .. results.Select(static update => new UpdateTestPlanResultRequest(
                update.Result.Id,
                new ShallowReference(update.Result.PointId.ToString(CultureInfo.InvariantCulture)),
                new ShallowReference(update.Result.TestCaseId.ToString(CultureInfo.InvariantCulture)),
                update.Result.TestCaseRevision,
                update.Result.TestCaseTitle,
                "Completed",
                update.Outcome,
                update.DurationInMs,
                update.ErrorMessage,
                update.StackTrace,
                update.AutomatedTestName,
                update.AutomatedTestStorage,
                update.AutomatedTestId)),
        ];

        using HttpRequestMessage request = CreateRequest(
            PatchMethod,
            BuildResultsUri(configuration.CollectionUri, configuration.Project, runId),
            configuration.AccessToken,
            payload,
            UpdateJsonSerializerOptions);

        await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<JsonElement>> GetPagedValuesAsync(AzureDevOpsPublishConfiguration configuration, Uri firstPageUri, CancellationToken cancellationToken)
    {
        List<JsonElement> values = [];
        HashSet<string> seenTokens = [with(StringComparer.Ordinal)];
        string? continuationToken = null;
        do
        {
            Uri pageUri = continuationToken is null
                ? firstPageUri
                : new Uri($"{firstPageUri.AbsoluteUri}&continuationToken={Uri.EscapeDataString(continuationToken)}", UriKind.Absolute);

            using HttpRequestMessage request = CreateRequest(HttpMethod.Get, pageUri, configuration.AccessToken);
            using var requestTimeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            requestTimeoutSource.CancelAfter(RequestTimeout);
            using HttpResponseMessage response = await SendCoreAsync(request, requestTimeoutSource.Token, cancellationToken, AttemptTimeout).ConfigureAwait(false);
            string payload = await ReadAsStringAsync(response.Content, requestTimeoutSource.Token).ConfigureAwait(false);

            using (JsonDocument document = ParseDocument(payload))
            {
                foreach (JsonElement value in GetRequiredProperty(document.RootElement, "value").EnumerateArray())
                {
                    values.Add(value.Clone());
                }
            }

            continuationToken = response.Headers.TryGetValues(ContinuationTokenHeaderName, out IEnumerable<string>? tokens)
                ? tokens.FirstOrDefault(static token => !RoslynString.IsNullOrWhiteSpace(token))
                : null;

            // A server that keeps returning the same token would otherwise make the selection loop forever.
            if (continuationToken is not null && !seenTokens.Add(continuationToken))
            {
                throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsTestPlanRepeatedContinuationToken);
            }
        }
        while (continuationToken is not null);

        return values;
    }

    private async Task<JsonDocument> SendForDocumentAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var requestTimeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        requestTimeoutSource.CancelAfter(RequestTimeout);
        using HttpResponseMessage response = await SendCoreAsync(request, requestTimeoutSource.Token, cancellationToken, AttemptTimeout).ConfigureAwait(false);
        return ParseDocument(await ReadAsStringAsync(response.Content, requestTimeoutSource.Token).ConfigureAwait(false));
    }

    private static JsonDocument ParseDocument(string payload)
    {
        try
        {
            return JsonDocument.Parse(payload);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsLivePublishingInvalidResponse, exception);
        }
    }

    private static Dictionary<string, string?> ReadWorkItemFields(JsonElement workItem)
    {
        Dictionary<string, string?> fields = [with(StringComparer.OrdinalIgnoreCase)];
        if (!workItem.TryGetProperty("workItemFields", out JsonElement workItemFields) || workItemFields.ValueKind != JsonValueKind.Array)
        {
            return fields;
        }

        // Azure DevOps encodes the fields as an array of single-property objects.
        foreach (JsonElement field in workItemFields.EnumerateArray())
        {
            if (field.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (JsonProperty property in field.EnumerateObject())
            {
                fields[property.Name] = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Null or JsonValueKind.Undefined => null,
                    _ => property.Value.GetRawText(),
                };
            }
        }

        return fields;
    }

    private static JsonElement GetRequiredProperty(JsonElement element, string propertyName)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? value
            : throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsLivePublishingInvalidResponse);

    private static int GetRequiredInt32(JsonElement element, string propertyName)
        => TryGetInt32(element, propertyName, out int value)
            ? value
            : throw new InvalidOperationException(AzureDevOpsResources.AzureDevOpsLivePublishingInvalidResponse);

    // Azure DevOps serializes some identifiers (for example shallow references) as strings.
    private static bool TryGetInt32(JsonElement element, string propertyName, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out JsonElement property)
            && property.ValueKind switch
            {
                JsonValueKind.Number => property.TryGetInt32(out value),
                JsonValueKind.String => int.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
                _ => false,
            };
    }

    private sealed record ShallowReference([property: JsonPropertyName("id")] string Id);

    private sealed record CreateTestPlanRunRequest(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("automated")] bool Automated,
        [property: JsonPropertyName("plan")] ShallowReference Plan,
        [property: JsonPropertyName("pointIds")] int[] PointIds,
        [property: JsonPropertyName("build")] BuildReference Build,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("startedDate")] DateTimeOffset StartedDate,
        [property: JsonPropertyName("pipelineReference")] PipelineReference? PipelineReference);

    private sealed record UpdateTestPlanResultRequest(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("testPoint")] ShallowReference TestPoint,
        [property: JsonPropertyName("testCase")] ShallowReference TestCase,
        [property: JsonPropertyName("testCaseRevision")] int TestCaseRevision,
        [property: JsonPropertyName("testCaseTitle")] string? TestCaseTitle,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("outcome")] string Outcome,
        [property: JsonPropertyName("durationInMs")] long DurationInMs,
        [property: JsonPropertyName("errorMessage")] string? ErrorMessage,
        [property: JsonPropertyName("stackTrace")] string? StackTrace,
        [property: JsonPropertyName("automatedTestName")] string AutomatedTestName,
        [property: JsonPropertyName("automatedTestStorage")] string AutomatedTestStorage,
        [property: JsonPropertyName("automatedTestId")] string AutomatedTestId);
}
