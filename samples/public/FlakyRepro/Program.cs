// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using FlakyRepro;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Extensions;

try
{
    PrototypeOptions options = PrototypeOptions.Parse(args);
    if (options.Help)
    {
        Console.WriteLine("""
            FlakyRepro: isolated serial MSTest prototype (not SDK dotnet test integration).
              --output <directory>          Directory for failure-only recipes.
              --filter-uid <uid> ...         Run only these tests in alphabetical order.
              --repro <recipe.json>          Replay the prefix and selected failure.
              --repro-test <uid>             Select a recorded failed test.
              --find-polluter                Search in fresh processes; requires --repro.
              --max-runs <1..128>            Search/replay child-run budget (default 32).
              --budget-seconds <1..600>      Overall deadline (default 120 seconds).
            """);
        return 0;
    }

    foreach (string name in Environment.GetEnvironmentVariables().Keys.Cast<string>())
    {
        string normalized = name.Replace("__", ":", StringComparison.Ordinal);
        if (normalized.StartsWith("mstest:", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("parallelism:", StringComparison.OrdinalIgnoreCase)
            || name is "TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS" or "TESTINGPLATFORM_VSTESTBRIDGE_RUNSETTINGS_FILE")
        {
            throw new ArgumentException("Ambient MSTest configuration/runsettings are unsupported by this prototype. Use a clean child environment.");
        }
    }

    if (options.ReproPath is not null)
    {
        return await new ReplaySearch(options).RunAsync();
    }

    List<string> hostArguments = ["--config-file", Path.Combine(AppContext.BaseDirectory, "testconfig.json")];
    if (options.Uids.Length > 0)
    {
        hostArguments.Add("--filter-uid");
        hostArguments.AddRange(options.Uids);
    }

    ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(hostArguments.ToArray());
    builder.AddMSTest(() => [typeof(PollutionTests).Assembly]);
    RecipeCapture capture = new(options.OutputDirectory);
    CompositeExtensionFactory<RecipeCapture> factory = new(_ => capture);
    builder.TestHost.AddDataConsumer(factory);
    builder.TestHost.AddTestSessionLifetimeHandler(factory);
    using ITestApplication app = await builder.BuildAsync();
    int exitCode = await app.RunAsync();
    try
    {
        capture.Finish(options.ObservationPath);
    }
    catch (Exception exception) when (options.ObservationPath is null
        && exception is IOException or UnauthorizedAccessException or InvalidDataException)
    {
        Console.Error.WriteLine($"Recipe was not saved; preserving test-host exit code: {exception.Message}");
    }

    return exitCode;
}
catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or ArgumentException
    or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
    or OperationCanceledException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine($"Prototype could not complete: {exception.Message}");
    return 3;
}
