using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentOutputBenchmark;

[TestClass]
public sealed class DiagnosticsFixture
{
    [TestInitialize]
    public void RecordLoadedBinaries()
    {
        string[] locations = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => !assembly.IsDynamic
                && (assembly.GetName().Name?.StartsWith("Microsoft.Testing.", StringComparison.Ordinal) == true
                    || assembly.GetName().Name?.StartsWith("MSTest.", StringComparison.Ordinal) == true
                    || assembly.GetName().Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.", StringComparison.Ordinal) == true))
            .Select(assembly => assembly.Location)
            .OrderBy(location => location, StringComparer.Ordinal)
            .ToArray();
        File.WriteAllText(
            Path.Combine(Environment.GetEnvironmentVariable("BENCH_STATE_DIRECTORY")!, "loaded-binaries.json"),
            System.Text.Json.JsonSerializer.Serialize(locations));
    }

    [TestMethod]
    [DataRow("row\\one|line\n[sentinel]")]
    [DataRow("row-two")]
    [DataRow("row-three")]
    public void RepeatedRows(string row)
    {
        if (Environment.GetEnvironmentVariable("BENCH_CASE") is "wrapper" or "retry")
        {
            return;
        }

        throw new InvalidOperationException(
            "Outer transport diagnostic. " + new string('N', 18000),
            new FormatException($"Malformed payload for {row}: expected integer 42, actual token QZ."));
    }

    [TestMethod]
    public void WrappedCause()
    {
        if (Environment.GetEnvironmentVariable("BENCH_CASE") == "rows")
        {
            return;
        }

        throw new InvalidOperationException(
            "Wrapper diagnostic. " + new string('W', 24000),
            new IOException("Configuration path C:\\agent\\input|special.cfg is absent; create the file before launching."));
    }

    [TestMethod]
    public void RetryThenPass()
    {
        if (Environment.GetEnvironmentVariable("BENCH_CASE") != "retry")
        {
            return;
        }

        string marker = Path.Combine(Environment.GetEnvironmentVariable("BENCH_STATE_DIRECTORY")!, "retry.marker");
        if (!File.Exists(marker))
        {
            File.WriteAllText(marker, "first attempt executed");
            throw new IOException("Transient first-attempt lock; not a final failure when retry passes.");
        }
    }

    [TestMethod]
    public void PassingControl()
    {
    }
}
