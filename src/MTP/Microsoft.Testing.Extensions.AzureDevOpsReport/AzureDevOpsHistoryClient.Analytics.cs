// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

using Microsoft.Testing.Platform;

namespace Microsoft.Testing.Extensions.AzureDevOpsReport;

internal sealed partial class AzureDevOpsHistoryClient
{
    private const int AnalyticsDurationBucketMilliseconds = 100;
    private const int MaxAnalyticsPages = 10;

    internal async Task<(Dictionary<string, FlakyStats> Flaky, Dictionary<string, DurationHistoryStats> Durations)> GetAnalyticsHistoryAsync(
        AzureDevOpsHistoryQuery query, string assemblyName, bool collectDurations, CancellationToken cancellationToken)
    {
        Uri endpoint = CreateAnalyticsEndpoint(query);
        string container = assemblyName.Replace("'", "''");
        string filter = FormattableString.Invariant(
            $"Pipeline/PipelineId eq {int.Parse(query.BuildDefinitionId, NumberStyles.None, CultureInfo.InvariantCulture)} and (Test/ContainerName eq '{container}.dll' or Test/ContainerName eq '{container}.exe') and CompletedDate ge {query.MinLastUpdatedDate.UtcDateTime:O} and CompletedDate lt {query.MaxLastUpdatedDate.UtcDateTime:O} and (Outcome eq 'Passed' or Outcome eq 'Failed')");
        string transform = collectDurations
            ? "/compute(ceiling(DurationSeconds mul 10) as Bucket)/groupby((Test/FullyQualifiedTestName,Outcome,Bucket),aggregate($count as Count))"
            : "/groupby((Test/FullyQualifiedTestName,Outcome),aggregate($count as Count))";
        Uri requestUri = new(endpoint, "?$apply=" + Uri.EscapeDataString($"filter({filter}){transform}"));
        HashSet<Uri> requested = [];
        var counts = new Dictionary<string, (int Passed, int Failed)>(StringComparer.OrdinalIgnoreCase);
        var histograms = new Dictionary<string, SortedDictionary<int, int>>(StringComparer.OrdinalIgnoreCase);
        while (requested.Count < MaxAnalyticsPages && requested.Add(requestUri))
        {
            using JsonDocument page = await SendWithRetryAsync(
                () =>
                {
                    HttpRequestMessage request = CreateRequest(query.AccessToken, requestUri.AbsoluteUri);
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", query.AccessToken);
                    return request;
                },
                response => ParseAnalyticsPageAsync(response, cancellationToken),
                cancellationToken).ConfigureAwait(false);

            foreach (JsonElement row in page.RootElement.GetProperty("value").EnumerateArray())
            {
                string? testName = row.GetProperty("Test").GetProperty("FullyQualifiedTestName").GetString();
                if (RoslynString.IsNullOrWhiteSpace(testName))
                {
                    continue;
                }

                int count = row.GetProperty("Count").GetInt32();
                if (count < 1)
                {
                    throw new FormatException("Azure DevOps Analytics returned a non-positive test result count.");
                }

                _ = counts.TryGetValue(testName!, out (int Passed, int Failed) testCounts);
                counts[testName!] = row.GetProperty("Outcome").GetString() switch
                {
                    "Passed" => (checked(testCounts.Passed + count), testCounts.Failed),
                    "Failed" => (testCounts.Passed, checked(testCounts.Failed + count)),
                    _ => throw new FormatException("Unexpected Azure DevOps Analytics test outcome."),
                };

                if (collectDurations && row.TryGetProperty("Bucket", out JsonElement bucketElement)
                    && bucketElement.ValueKind != JsonValueKind.Null && bucketElement.GetDouble() is > 0 and <= int.MaxValue and double bucketValue)
                {
                    int bucket = (int)bucketValue;
                    if (!histograms.TryGetValue(testName!, out SortedDictionary<int, int>? histogram))
                    {
                        histogram = [];
                        histograms.Add(testName!, histogram);
                    }

                    _ = histogram.TryGetValue(bucket, out int bucketCount);
                    histogram[bucket] = checked(bucketCount + count);
                }
            }

            if (!page.RootElement.TryGetProperty("@odata.nextLink", out JsonElement nextLink))
            {
                return (
                    counts.ToDictionary(static entry => entry.Key, static entry => new FlakyStats(entry.Value.Passed, entry.Value.Failed), StringComparer.OrdinalIgnoreCase),
                    histograms.ToDictionary(static entry => entry.Key, static entry => ComputeDurationStats(entry.Value), StringComparer.OrdinalIgnoreCase));
            }

            if (!Uri.TryCreate(endpoint, nextLink.GetString(), out Uri? nextUri)
                || !string.Equals(endpoint.GetLeftPart(UriPartial.Path), nextUri.GetLeftPart(UriPartial.Path), StringComparison.Ordinal))
            {
                throw new FormatException("Azure DevOps Analytics returned a continuation outside the test-results endpoint.");
            }

            requestUri = nextUri;
        }

        throw new FormatException("Azure DevOps Analytics test-result pagination did not complete.");
    }

    private static Uri CreateAnalyticsEndpoint(AzureDevOpsHistoryQuery query)
    {
        var collection = new Uri(query.CollectionUri, UriKind.Absolute);
        const string LegacyHostSuffix = ".visualstudio.com";
        string? organization = null;
        if (collection.Scheme == Uri.UriSchemeHttps)
        {
            if (string.Equals(collection.Host, "dev.azure.com", StringComparison.OrdinalIgnoreCase)
                && collection.AbsolutePath.Trim('/').Split('/') is [string segment])
            {
                organization = segment;
            }
            else if (collection.Host.EndsWith(LegacyHostSuffix, StringComparison.OrdinalIgnoreCase)
                && collection.AbsolutePath is "/" or "/DefaultCollection/")
            {
                organization = collection.Host.Substring(0, collection.Host.Length - LegacyHostSuffix.Length);
            }
        }

        return organization is not null && Regex.IsMatch(organization, @"\A[A-Za-z0-9-]+\z")
            ? new Uri($"https://analytics.dev.azure.com/{organization}/{Uri.EscapeDataString(query.TeamProject)}/_odata/v4.0-preview/TestResults")
            : throw new NotSupportedException("Azure DevOps Analytics history requires an Azure DevOps Services collection URI.");
    }

    private static async Task<JsonDocument> ParseAnalyticsPageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
#pragma warning disable CA2016 // CancellationToken overload is unavailable on all target frameworks.
        using Stream content = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
#pragma warning restore CA2016
        return await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static DurationHistoryStats ComputeDurationStats(SortedDictionary<int, int> histogram)
    {
        int sampleCount = histogram.Values.Sum();
        int p95Rank = (int)Math.Ceiling(sampleCount * 0.95);
        int p99Rank = (int)Math.Ceiling(sampleCount * 0.99);
        int cumulativeCount = 0;
        double p95 = 0;
        foreach (KeyValuePair<int, int> bucket in histogram)
        {
            cumulativeCount += bucket.Value;
            double upperBound = bucket.Key * (double)AnalyticsDurationBucketMilliseconds;
            if (p95 == 0 && cumulativeCount >= p95Rank)
            {
                p95 = upperBound;
            }

            if (cumulativeCount >= p99Rank)
            {
                return new DurationHistoryStats(p95, upperBound, sampleCount);
            }
        }

        throw new FormatException("Azure DevOps Analytics returned an empty duration histogram.");
    }
}
