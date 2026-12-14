// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

namespace MSTest.Analyzers.FSharp.Acceptance.IntegrationTests;

public sealed partial class FSharpAnalyzersTests
{
    [TestMethod]
    [DataRow("Rows", true)]
    [DataRow("RowsClr", false)]
    public async Task DataSecondReview_DynamicData_UsesCompiledMemberName(string memberName, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

[<TestClass>]
type Tests() =
    [<CompiledName("RowsClr")>]
    static member Rows() = [| [| box 1 |] |]
    [<TestMethod; DynamicData("{{memberName}}")>]
    member _.Run(value: int) = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: shouldReport ? FindingsExitCode : 0, rule: "MSTEST0018");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0018", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual($"'[DynamicData]' member 'Tests.{memberName}' cannot be found", diagnostic.GetProperty("message").GetProperty("text").GetString());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }

    [TestMethod]
    [DataRow("Display", true)]
    [DataRow("DisplayClr", false)]
    public async Task DataSecondReview_DynamicDataDisplayName_UsesCompiledMemberName(string memberName, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open System.Reflection
open Microsoft.VisualStudio.TestTools.UnitTesting

[<TestClass>]
type Tests() =
    static member Rows() = [| [| box 1 |] |]
    [<CompiledName("DisplayClr")>]
    static member Display(methodInfo: MethodInfo, data: obj array) = "row"
    [<TestMethod; DynamicData("Rows", DynamicDataDisplayName = "{{memberName}}")>]
    member _.Run(value: int) = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: shouldReport ? FindingsExitCode : 0, rule: "MSTEST0018");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0018", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual($"'[DynamicData]' member 'Tests.{memberName}' cannot be found", diagnostic.GetProperty("message").GetProperty("text").GetString());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }

    [TestMethod]
    [DataRow("Ready", true)]
    [DataRow("ReadyClr", false)]
    public async Task DataSecondReview_MemberCondition_UsesCompiledMemberName(string memberName, bool shouldReport)
    {
        string source = $$"""
namespace Consumer
open Microsoft.VisualStudio.TestTools.UnitTesting

type Conditions =
    [<CompiledName("ReadyClr")>]
    static member Ready() = true

[<TestClass; MemberCondition(typeof<Conditions>, "{{memberName}}")>]
type Tests() =
    [<TestMethod>]
    member _.Run() = ()
""";
        JsonElement[] diagnostics = await AnalyzeAsync(source, expectedExitCode: shouldReport ? FindingsExitCode : 0, rule: "MSTEST0070");
        if (shouldReport)
        {
            JsonElement diagnostic = Assert.ContainsSingle(diagnostics);
            Assert.AreEqual("MSTEST0070", diagnostic.GetProperty("ruleId").GetString());
            Assert.AreEqual($"'[MemberCondition]' member 'Conditions.{memberName}' cannot be found", diagnostic.GetProperty("message").GetProperty("text").GetString());
        }
        else
        {
            Assert.IsEmpty(diagnostics);
        }
    }

    [TestMethod]
    [DataRow("Windows", true)]
    [DataRow("Linux", false)]
    public async Task DataSecondReview_EditorPartialSnapshot_DefersAssemblyOSComparison(string assemblyPlatform, bool matches)
    {
        string program = $$""""
namespace EditorHost
open System
open System.IO
open FSharp.Analyzers.SDK
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Diagnostics
open FSharp.Compiler.Text
open Microsoft.VisualStudio.TestTools.UnitTesting
open MSTest.Analyzers.FSharp

module Program =
    [<EntryPoint>]
    let main _ =
        async {
            let sample = """
namespace Consumer
open System.Runtime.Versioning
open Microsoft.VisualStudio.TestTools.UnitTesting

[<assembly: OSCondition(OperatingSystems.{{assemblyPlatform}})>]
do ()

[<TestClass; SupportedOSPlatform("windows")>]
type Tests() =
    [<TestMethod; SupportedOSPlatform("windows")>]
    member _.Run() = ()
    [<TestMethod>]
    static member Invalid() = ()
"""
            let samplePath = Path.Combine(Directory.GetCurrentDirectory(), "Sample.fs")
            File.WriteAllText(samplePath, sample)
            let checker = FSharpChecker.Create(keepAssemblyContents = true)
            let references =
                (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") :?> string).Split(Path.PathSeparator)
                |> Array.map (fun path -> "-r:" + path)
            let options =
                checker.GetProjectOptionsFromCommandLineArgs(
                    samplePath + ".fsproj",
                    [| "--target:library"; "--targetprofile:netcore"; "--noframework"; yield! references; samplePath |])
                |> fun options -> { options with SourceFiles = [| samplePath |]; OtherOptions = options.OtherOptions |> Array.filter ((<>) samplePath) }
            let! project = checker.ParseAndCheckProject(options)
            let errors = project.Diagnostics |> Array.filter (fun diagnostic -> diagnostic.Severity = FSharpDiagnosticSeverity.Error)
            if not (Array.isEmpty errors) then
                failwithf "Sample failed to type-check: %A" errors
            let text = SourceText.ofString sample
            let! parsed, answer = checker.ParseAndCheckFileInProject(samplePath, 0, text, options)
            let checkedFile =
                match answer with
                | FSharpCheckFileAnswer.Succeeded results -> results
                | FSharpCheckFileAnswer.Aborted -> failwith "Sample type-check was aborted."
            let context: EditorContext = {
                FileName = samplePath
                SourceText = text
                ParseFileResults = parsed
                CheckFileResults = Some checkedFile
                TypedTree = checkedFile.ImplementationFile
                CheckProjectResults = Some project
                ProjectOptions = AnalyzerProjectOptions.BackgroundCompilerOptions options
                AnalyzerIgnoreRanges = Map.empty
            }
            let! full = Analyzers.analyzeEditor context
            let expectedNames = {{(matches ? "[]" : "[ \"Run\"; \"Tests\" ]")}}
            let expectedPlatformMessages =
                expectedNames
                |> List.map (fun name -> $"Platform compatibility attributes on test '{name}' are not represented by a compatible '[OSCondition]' attribute")
                |> List.sort
            let platformMessages =
                full |> List.filter (fun message -> message.Code = "MSTEST0084")
                |> List.map (fun message -> message.Message) |> List.sort
            if platformMessages <> expectedPlatformMessages then
                failwithf "Unexpected full-project OS diagnostics: %A" full
            let local = full |> List.filter (fun message -> message.Code <> "MSTEST0084")
            match local with
            | [ message ] when message.Code = "MSTEST0003" && message.Message = "Test method 'Invalid' signature is invalid" -> ()
            | _ -> failwithf "Expected the independent signature diagnostic: %A" local
            let! partial = Analyzers.analyzeEditor { context with CheckProjectResults = None }
            if partial <> local then
                failwithf "Partial snapshot must defer assembly OS comparison but preserve file diagnostics: %A" partial
            let! restored = Analyzers.analyzeEditor context
            if restored <> full then
                failwithf "Restoring project metadata changed diagnostics: %A" restored
            printfn "DATA_SECOND_REVIEW:FULL_OS=%d;PARTIAL_OS=0;LOCAL=1;RESTORED=true" expectedNames.Length
            return 0
        }
        |> Async.RunSynchronously
"""";
        using TestAsset asset = await GenerateConsumerAsync(program, editorHost: true);
        await WriteRuleConfigurationAsync(asset.TargetAssetPath, ["MSTEST0003", "MSTEST0084"]);
        await DotnetCli.RunAsync($"build \"{asset.TargetAssetPath}\"", cancellationToken: testContext.CancellationToken);
        await AssertPackedProvenanceAsync(asset.TargetAssetPath);
        using DotnetMuxer host = new();
        int exitCode = await host.ExecuteAsync(
            $"\"{Path.Combine(asset.TargetAssetPath, "bin", "Debug", "net10.0", "Consumer.dll")}\"",
            asset.TargetAssetPath,
            testContext.CancellationToken);
        Assert.AreEqual(0, exitCode, host.StandardOutput + host.StandardError);
        Assert.AreEqual(
            $"DATA_SECOND_REVIEW:FULL_OS={(matches ? 0 : 2)};PARTIAL_OS=0;LOCAL=1;RESTORED=true",
            host.StandardOutput.Trim());
    }
}
