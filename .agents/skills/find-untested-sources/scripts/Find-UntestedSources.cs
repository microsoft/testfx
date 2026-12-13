#!/usr/bin/env dotnet
#:package Microsoft.CodeAnalysis.CSharp@4.14.0
#:include Find-UntestedSources.Discovery.cs
#:include Find-UntestedSources.Analysis.cs

// Find-UntestedSources.cs
//
// Static, parse-only analysis (no compilation, no metadata, no test execution)
// that produces a JSON report of which C# source files have at least one C#
// test file referencing one of their declared types, and which do not.
//
// Pipeline:
//   1. Walk the repo for *.cs (skip bin/obj/.g.cs/.Designer.cs).
//   2. Classify each file as test vs source by walking up to the nearest .csproj
//      and checking for Microsoft.NET.Test.Sdk / MSTest.Sdk / Microsoft.Testing.Platform
//      references, or a project name ending in .Tests / .Test / .UnitTests /
//      .IntegrationTests / .E2E / .EndToEnd.
//   3. Build a source index in parallel: per source file, parse with
//      CSharpSyntaxTree.ParseText (NO Compilation, NO MetadataReferences),
//      record every class/record/struct/interface/enum/delegate declaration
//      as (ShortName, Namespace, File).
//   4. Scan each test file in parallel: parse, collect `using` directives and
//      enclosing namespace, walk identifier tokens, look them up in the index,
//      disambiguate by namespace match against the test file's usings.
//   5. Invert into source -> [tests] map, identify unreferenced source files,
//      and emit JSON sorted by declaration count descending (highest API
//      surface first).
//
// Output: JSON to stdout. Diagnostics to stderr.
//
// Layout: this entry point holds the pipeline. #:include pulls in
// Find-UntestedSources.Discovery.cs (steps 1-2 and test-project mapping) and
// Find-UntestedSources.Analysis.cs (steps 3-4), which requires .NET SDK
// 10.0.300 or later.
//
// Usage:
//   dotnet run Find-UntestedSources.cs -- <repo-root> [--top N]
//
// Output schema:
//   {
//     "repo": "<abs path>",
//     "counts": { "source_files", "test_files", "untested_files", "paired_files" },
//     "untested": [ { "source", "decl_count", "suggested_test_path" }, ... ],
//     "source_to_tests": { "<source>": ["<test1>", "<test2>", ...], ... }
//   }

using System.Collections.Concurrent;
using System.Text.Json;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: dotnet run Find-UntestedSources.cs -- <repo-root> [--top N]");
    return 1;
}

string root = Path.GetFullPath(args[0]);
if (!Directory.Exists(root))
{
    Console.Error.WriteLine($"Not a directory: {root}");
    return 1;
}

int topN = int.MaxValue;
for (int i = 1; i < args.Length - 1; i++)
{
    if (args[i] == "--top" && int.TryParse(args[i + 1], out var n))
    {
        topN = n;
    }
}

var swTotal = System.Diagnostics.Stopwatch.StartNew();

// 1. Discover .cs files
var allCs = new List<string>();
foreach (var f in EnumerateCsFiles(root))
{
    allCs.Add(f);
}
Log($"Discovered {allCs.Count} .cs files");

// 2. Classify by walking up to nearest .csproj
var projectForDir = new ConcurrentDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
var isTestProject = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

string? ProjectFor(string filePath)
{
    var dir = Path.GetDirectoryName(filePath)!;
    return projectForDir.GetOrAdd(dir, d =>
    {
        var cur = d;
        while (cur is not null && cur.Length >= root.Length)
        {
            string[] csprojs;
            try { csprojs = Directory.GetFiles(cur, "*.csproj"); }
            catch { csprojs = Array.Empty<string>(); }
            if (csprojs.Length > 0)
            {
                // Sort to keep selection deterministic when multiple .csproj
                // files coexist in the same directory.
                Array.Sort(csprojs, StringComparer.Ordinal);
                return csprojs[0];
            }
            cur = Path.GetDirectoryName(cur);
        }
        return null;
    });
}

bool IsTest(string filePath)
{
    var proj = ProjectFor(filePath);
    if (proj is null)
    {
        return false;
    }
    return isTestProject.GetOrAdd(proj, ClassifyProjectAsTest);
}

var sourceFiles = new List<string>();
var testFiles = new List<string>();
foreach (var f in allCs)
{
    if (IsTest(f))
    {
        testFiles.Add(f);
    }
    else
    {
        sourceFiles.Add(f);
    }
}
Log($"Classified: {sourceFiles.Count} source, {testFiles.Count} test");

// 3. Build source index (parse-only, no Compilation)
var declsByShort = new ConcurrentDictionary<string, List<Decl>>(StringComparer.Ordinal);
var declsByFile = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

var swIndex = System.Diagnostics.Stopwatch.StartNew();
Parallel.ForEach(sourceFiles, file => IndexSourceFile(file, declsByShort, declsByFile));
swIndex.Stop();
Log($"Indexed {sourceFiles.Count} source files in {swIndex.ElapsedMilliseconds} ms ({declsByShort.Count} distinct short names)");

// 4. Scan test files
var sourceToTests = new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.Ordinal);
foreach (var s in sourceFiles)
{
    sourceToTests[s] = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
}

var swScan = System.Diagnostics.Stopwatch.StartNew();
Parallel.ForEach(testFiles, file => ScanTestFile(file, declsByShort, sourceToTests));
swScan.Stop();
Log($"Scanned {testFiles.Count} test files in {swScan.ElapsedMilliseconds} ms");

// 5. Build suggested test paths for untested files
var untested = sourceToTests
    .Where(kv => kv.Value.IsEmpty)
    .Select(kv => kv.Key)
    .OrderBy(s => s, StringComparer.Ordinal)
    .ToList();

// Cache: source proj -> candidate test project paths
var testProjectsByProductionProject = BuildProductionToTestProjectMap(root);

string? SuggestTestPath(string srcFile)
{
    var proj = ProjectFor(srcFile);
    if (proj is null)
    {
        return null;
    }
    if (!testProjectsByProductionProject.TryGetValue(proj, out var testProj))
    {
        return null;
    }
    var srcProjDir = Path.GetDirectoryName(proj)!;
    var testProjDir = Path.GetDirectoryName(testProj)!;
    var rel = Path.GetRelativePath(srcProjDir, srcFile);
    var relDir = Path.GetDirectoryName(rel) ?? "";
    var fname = Path.GetFileNameWithoutExtension(rel);
    return Path.Combine(testProjDir, relDir, fname + "Tests.cs");
}

// 6. Emit JSON
var untestedReport = untested.Select(s => new
{
    source = ToRel(root, s),
    decl_count = declsByFile.TryGetValue(s, out var c) ? c : 0,
    suggested_test_path = SuggestTestPath(s) is string p ? ToRel(root, p) : null,
})
.OrderByDescending(x => x.decl_count)
.ThenBy(x => x.source, StringComparer.Ordinal)
.Take(topN)
.ToList();

var pairedReport = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
foreach (var kv in sourceToTests)
{
    if (kv.Value.IsEmpty)
    {
        continue;
    }
    pairedReport[ToRel(root, kv.Key)] = kv.Value.Keys
        .Select(t => ToRel(root, t))
        .OrderBy(s => s, StringComparer.Ordinal)
        .ToList();
}

swTotal.Stop();
var result = new
{
    repo = root,
    elapsed_ms = swTotal.ElapsedMilliseconds,
    counts = new
    {
        source_files = sourceFiles.Count,
        test_files = testFiles.Count,
        untested_files = untested.Count,
        paired_files = sourceFiles.Count - untested.Count,
    },
    untested = untestedReport,
    source_to_tests = pairedReport,
};

var opts = new JsonSerializerOptions
{
    WriteIndented = true,
    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
};
Console.WriteLine(JsonSerializer.Serialize(result, opts));
Log($"Total time: {swTotal.ElapsedMilliseconds} ms");
return 0;

// ============================================================================
// Local helpers (discovery and analysis helpers live in the included files)
// ============================================================================

static string ToRel(string root, string path)
{
    try { return Path.GetRelativePath(root, path).Replace('\\', '/'); }
    catch { return path; }
}

static void Log(string msg) => Console.Error.WriteLine($"[find-untested-sources] {msg}");
