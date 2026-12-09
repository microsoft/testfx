// Find-UntestedSources.Discovery.cs: file enumeration and test-project classification.
//
// Included by Find-UntestedSources.cs through #:include. Run the entry-point
// file, not this one.

partial class Program
{
    static IEnumerable<string> EnumerateCsFiles(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> subdirs;
            try { subdirs = Directory.EnumerateDirectories(dir); }
            catch { continue; }
            foreach (var sub in subdirs)
            {
                var name = Path.GetFileName(sub);
                if (name.Length == 0)
                {
                    continue;
                }
                if (string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "obj", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, ".vs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "packages", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith(".", StringComparison.Ordinal))
                {
                    continue;
                }
                stack.Push(sub);
            }
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.cs"); }
            catch { continue; }
            foreach (var f in files)
            {
                if (IsSkippedFile(f))
                {
                    continue;
                }
                yield return f;
            }
        }
    }

    static bool IsSkippedFile(string path)
    {
        string[] skippedSuffixes =
        {
            ".g.cs",
            ".Designer.cs",
            ".AssemblyInfo.cs",
            ".AssemblyAttributes.cs",
            ".GlobalUsings.g.cs",
        };
        foreach (var suffix in skippedSuffixes)
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    static bool ClassifyProjectAsTest(string csproj)
    {
        var name = Path.GetFileNameWithoutExtension(csproj);
        string[] testSuffixes = { ".Tests", ".Test", ".UnitTests", ".IntegrationTests", ".E2E", ".EndToEnd", ".Spec", ".Specs" };
        foreach (var suf in testSuffixes)
        {
            if (name.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        try
        {
            var content = File.ReadAllText(csproj);
            if (content.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)) { return true; }
            if (content.Contains("MSTest.Sdk", StringComparison.OrdinalIgnoreCase)) { return true; }
            if (content.Contains("Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase)) { return true; }
            if (content.Contains("<IsTestProject>true</IsTestProject>", StringComparison.OrdinalIgnoreCase)) { return true; }
            if (content.Contains("xunit", StringComparison.OrdinalIgnoreCase)) { return true; }
            if (content.Contains("NUnit", StringComparison.OrdinalIgnoreCase)) { return true; }
            if (content.Contains("TUnit", StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        catch
        {
        }
        return false;
    }

    static Dictionary<string, string> BuildProductionToTestProjectMap(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<string> allCsproj;
        try
        {
            allCsproj = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories).ToList();
        }
        catch
        {
            return map;
        }
        // Sort so the deterministic "first write wins" rule below selects the
        // same test project across runs/machines regardless of filesystem
        // enumeration order.
        allCsproj.Sort(StringComparer.Ordinal);
        foreach (var testProj in allCsproj)
        {
            if (!ClassifyProjectAsTest(testProj))
            {
                continue;
            }
            string content;
            try { content = File.ReadAllText(testProj); }
            catch { continue; }
            var testDir = Path.GetDirectoryName(testProj)!;
            var matches = System.Text.RegularExpressions.Regex.Matches(content,
                @"<ProjectReference\s+Include=""([^""]+)""");
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                var rel = m.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar);
                var abs = Path.GetFullPath(Path.Combine(testDir, rel));
                if (File.Exists(abs) && !map.ContainsKey(abs))
                {
                    map[abs] = testProj;
                }
            }
        }
        return map;
    }
}
