// Find-UntestedSources.Analysis.cs: source indexing and test-file scanning.
//
// Included by Find-UntestedSources.cs through #:include. Run the entry-point
// file, not this one.

using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

partial class Program
{
    static void IndexSourceFile(
        string file,
        ConcurrentDictionary<string, List<Decl>> declsByShort,
        ConcurrentDictionary<string, int> declsByFile)
    {
        string text;
        try { text = File.ReadAllText(file); }
        catch { return; }
        var tree = CSharpSyntaxTree.ParseText(text);
        var rootNode = tree.GetRoot();
        int count = 0;
        foreach (var node in rootNode.DescendantNodes())
        {
            string? name = node switch
            {
                BaseTypeDeclarationSyntax t => t.Identifier.ValueText,
                DelegateDeclarationSyntax d => d.Identifier.ValueText,
                _ => null,
            };
            if (name is null || name.Length == 0)
            {
                continue;
            }
            var ns = GetNamespaceFor(node);
            var decl = new Decl(name, ns, file);
            var list = declsByShort.GetOrAdd(name, _ => new List<Decl>());
            lock (list)
            {
                list.Add(decl);
            }
            count++;
        }
        declsByFile[file] = count;
    }

    static void ScanTestFile(
        string file,
        ConcurrentDictionary<string, List<Decl>> declsByShort,
        ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> sourceToTests)
    {
        string text;
        try { text = File.ReadAllText(file); }
        catch { return; }
        var tree = CSharpSyntaxTree.ParseText(text);
        var rootNode = tree.GetRoot();

        var usings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var u in rootNode.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var nm = u.Name?.ToString();
            if (!string.IsNullOrEmpty(nm))
            {
                usings.Add(nm);
            }
        }
        var localNs = rootNode.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>()
            .FirstOrDefault()?.Name.ToString() ?? "";

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tok in rootNode.DescendantTokens())
        {
            if (tok.IsKind(SyntaxKind.IdentifierToken))
            {
                ids.Add(tok.ValueText);
            }
        }

        var refs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (!declsByShort.TryGetValue(id, out var decls))
            {
                continue;
            }
            List<Decl>? preferred = null;
            foreach (var d in decls)
            {
                // Declarations in the global namespace are visible without a
                // using directive, so accept them unconditionally. (Skipping
                // them previously meant types declared without a namespace were
                // never attributed to any test file.)
                if (d.Namespace.Length == 0
                    || usings.Contains(d.Namespace)
                    || d.Namespace == localNs
                    || (localNs.Length > 0 && localNs.StartsWith(d.Namespace + ".", StringComparison.Ordinal))
                    || IsUsingPrefix(usings, d.Namespace))
                {
                    (preferred ??= new List<Decl>()).Add(d);
                }
            }
            // Strict: skip identifiers whose declarations don't match any namespace
            // visible to this test file. Avoids the noise where a common identifier
            // (e.g., a type name shared across unrelated projects) gets attributed
            // to every file declaring something with the same short name.
            if (preferred is null)
            {
                continue;
            }
            foreach (var d in preferred)
            {
                refs.Add(d.File);
            }
        }

        foreach (var src in refs)
        {
            sourceToTests[src][file] = 0;
        }
    }

    static string GetNamespaceFor(SyntaxNode node)
    {
        // Walk all enclosing namespace declarations and join from outermost to
        // innermost so nested blocks (namespace A { namespace B { ... } }) yield
        // "A.B" rather than just "B".
        List<string>? parts = null;
        foreach (var ns in node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
        {
            (parts ??= new List<string>()).Add(ns.Name.ToString());
        }
        if (parts is null)
        {
            return "";
        }
        parts.Reverse();
        return string.Join(".", parts);
    }

    static bool IsUsingPrefix(HashSet<string> usings, string ns)
    {
        if (ns.Length == 0)
        {
            return false;
        }
        foreach (var u in usings)
        {
            if (ns.StartsWith(u + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}

internal readonly record struct Decl(string ShortName, string Namespace, string File);
