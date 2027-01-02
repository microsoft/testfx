// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

/// <summary>
/// MSTEST0049: <inheritdoc cref="Resources.FlowTestContextCancellationTokenTitle"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class FlowTestContextCancellationTokenAnalyzer : DiagnosticAnalyzer
{
    private static readonly LocalizableResourceString Title = new(nameof(Resources.FlowTestContextCancellationTokenTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.FlowTestContextCancellationTokenDescription), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.FlowTestContextCancellationTokenMessageFormat), Resources.ResourceManager, typeof(Resources));

    internal const string TestContextMemberNamePropertyKey = nameof(TestContextMemberNamePropertyKey);
    internal const string CancellationTokenParameterNamePropertyKey = nameof(CancellationTokenParameterNamePropertyKey);

    internal static readonly DiagnosticDescriptor FlowTestContextCancellationTokenRule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.FlowTestContextCancellationTokenRuleId,
        Title,
        MessageFormat,
        Description,
        Category.Usage,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
        = [FlowTestContextCancellationTokenRule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        // Stryker disable once Statement: concurrent execution only affects scheduling, not the reported diagnostics.
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(context =>
        {
            // Get the required symbols
            if (!context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemThreadingCancellationToken, out INamedTypeSymbol? cancellationTokenSymbol) ||
                !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTestContext, out INamedTypeSymbol? testContextSymbol) ||
                !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingClassCleanupAttribute, out INamedTypeSymbol? classCleanupAttributeSymbol) ||
                !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingAssemblyCleanupAttribute, out INamedTypeSymbol? assemblyCleanupAttributeSymbol) ||
                !context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingTestMethodAttribute, out INamedTypeSymbol? testMethodAttributeSymbol))
            {
                return;
            }

            context.Compilation.TryGetOrCreateTypeByMetadataName(WellKnownTypeNames.SystemLinqExpressionsExpression1, out INamedTypeSymbol? linqExpressionType);

            context.RegisterOperationAction(
                context => AnalyzeInvocation(context, cancellationTokenSymbol, testContextSymbol, classCleanupAttributeSymbol, assemblyCleanupAttributeSymbol, testMethodAttributeSymbol, linqExpressionType),
                OperationKind.Invocation);
        });
    }

    private static void AnalyzeInvocation(
        OperationAnalysisContext context,
        INamedTypeSymbol cancellationTokenSymbol,
        INamedTypeSymbol testContextSymbol,
        INamedTypeSymbol classCleanupAttributeSymbol,
        INamedTypeSymbol assemblyCleanupAttributeSymbol,
        INamedTypeSymbol testMethodAttributeSymbol,
        INamedTypeSymbol? linqExpressionType)
    {
        var invocationOperation = (IInvocationOperation)context.Operation;

        // Check if we're in a context where a TestContext is already available or could be made available.
        if (!HasOrCouldHaveTestContextInScope(context, testContextSymbol, classCleanupAttributeSymbol, assemblyCleanupAttributeSymbol, testMethodAttributeSymbol, out string? testContextMemberNameInScope, out TestContextState? testContextState))
        {
            return;
        }

        if (GetUnflowedCancellationTokenParameter(invocationOperation, cancellationTokenSymbol, linqExpressionType) is not { } cancellationTokenParameter)
        {
            return;
        }

        // Pass a non-null parameter name when the code fix must use a named argument.
        int indexOfParameterCorrespondingToLastExplicitArgument = invocationOperation.Arguments.LastOrDefault(arg => arg.ArgumentKind == ArgumentKind.Explicit)?.Parameter?.Ordinal ?? -1;
        string? cancellationTokenParameterName = cancellationTokenParameter.Ordinal != indexOfParameterCorrespondingToLastExplicitArgument + 1
            ? cancellationTokenParameter.Name
            : null;

        context.ReportDiagnostic(invocationOperation.Syntax.CreateDiagnostic(FlowTestContextCancellationTokenRule, properties: GetPropertiesBag(testContextMemberNameInScope, testContextState, cancellationTokenParameterName)));

        static ImmutableDictionary<string, string?> GetPropertiesBag(string? testContextMemberNameInScope, TestContextState? testContextState, string? cancellationTokenParameterName)
        {
            ImmutableDictionary<string, string?> properties = ImmutableDictionary<string, string?>.Empty;
            properties = testContextMemberNameInScope is not null
                ? properties.Add(TestContextMemberNamePropertyKey, testContextMemberNameInScope)
                : properties.Add(nameof(TestContextState), testContextState.ToString());

            if (cancellationTokenParameterName is not null)
            {
                properties = properties.Add(CancellationTokenParameterNamePropertyKey, cancellationTokenParameterName);
            }

            return properties;
        }
    }

    /// <summary>
    /// Gets the <see cref="System.Threading.CancellationToken"/> parameter that an invocation could receive but does not:
    /// either an omitted optional parameter or the parameter of an overload that accepts a token.
    /// </summary>
    internal static IParameterSymbol? GetUnflowedCancellationTokenParameter(IInvocationOperation invocationOperation, INamedTypeSymbol cancellationTokenSymbol, INamedTypeSymbol? linqExpressionType)
    {
        IMethodSymbol method = invocationOperation.TargetMethod;
        IParameterSymbol? cancellationTokenParameter = method.Parameters.LastOrDefault(p => SymbolEqualityComparer.Default.Equals(p.Type, cancellationTokenSymbol));
        IParameterSymbol? unflowedParameter;
        if (cancellationTokenParameter is null)
        {
            // Look for other overloads that accept a CancellationToken.
            unflowedParameter = GetCancellationTokenParameterOfOverloadWithCancellationToken(method, cancellationTokenSymbol);
        }
        else if (!cancellationTokenParameter.HasExplicitDefaultValue)
        {
            // A required CancellationToken parameter is always passed explicitly, so even CancellationToken.None
            // or default(CancellationToken) is considered intentional.
            return null;
        }
        else
        {
            unflowedParameter = invocationOperation.Arguments.Any(arg => arg.ArgumentKind == ArgumentKind.Explicit && SymbolEqualityComparer.Default.Equals(arg.Parameter, cancellationTokenParameter))
                ? null
                : cancellationTokenParameter;
        }

        // Skip invocations inside expression trees, where the code fix cannot be applied.
        return unflowedParameter is not null && !IsInsideExpressionTree(invocationOperation, linqExpressionType)
            ? unflowedParameter
            : null;
    }

    private static bool IsInsideExpressionTree(IOperation operation, INamedTypeSymbol? linqExpressionType)
    {
        if (linqExpressionType is null)
        {
            return false;
        }

        IOperation? current = operation.Parent;
        while (current is not null)
        {
            if (current is IAnonymousFunctionOperation or ILocalFunctionOperation)
            {
                return SymbolEqualityComparer.Default.Equals(
                    current.Parent?.Type?.OriginalDefinition, linqExpressionType);
            }

            current = current.Parent;
        }

        return false;
    }

    private static IParameterSymbol? GetCancellationTokenParameterOfOverloadWithCancellationToken(IMethodSymbol method, INamedTypeSymbol cancellationTokenSymbol)
    {
        // Look for overloads of the same method that accept CancellationToken
        INamedTypeSymbol containingType = method.ContainingType;

        foreach (ISymbol member in containingType.GetMembers(method.Name))
        {
            if (member is IMethodSymbol candidateMethod &&
                candidateMethod.MethodKind == method.MethodKind &&
                candidateMethod.IsStatic == method.IsStatic)
            {
                // Check if this method has the same parameters plus a CancellationToken
                if (GetCancellationTokenParameterIfCandidateIsValid(method, candidateMethod, cancellationTokenSymbol) is { } parameter)
                {
                    return parameter;
                }
            }
        }

        return null;
    }

    private static bool HasOrCouldHaveTestContextInScope(
        OperationAnalysisContext context,
        INamedTypeSymbol testContextSymbol,
        INamedTypeSymbol classCleanupAttributeSymbol,
        INamedTypeSymbol assemblyCleanupAttributeSymbol,
        INamedTypeSymbol testMethodAttributeSymbol,
        out string? testContextMemberNameInScope,
        [NotNullWhen(true)] out TestContextState? testContextState)
    {
        testContextMemberNameInScope = null;
        testContextState = null;

        if (context.ContainingSymbol is not IMethodSymbol method)
        {
            return false;
        }

        // We have a TestContext in scope (as a parameter)
        if (method.Parameters.FirstOrDefault(p => testContextSymbol.Equals(p.Type, SymbolEqualityComparer.Default)) is { } testContextParameter)
        {
            testContextMemberNameInScope = testContextParameter.Name;
            testContextState = TestContextState.InScope;
            return true;
        }

        // We have a TestContext in scope (as a field or property, possibly inherited from a base class)
        if (!method.IsStatic &&
            GetTypeAndBaseTypes(method.ContainingType).SelectMany(type => type.GetMembers()).FirstOrDefault(IsReadableTestContextMember) is { } testContextMember)
        {
            testContextMember = (testContextMember as IFieldSymbol)?.AssociatedSymbol ?? testContextMember;
            // Workaround https://github.com/dotnet/roslyn/issues/70208
            // https://github.com/dotnet/roslyn/blob/f25ae8e02a91169f45060951a168b233ad588ed3/src/Compilers/CSharp/Portable/Symbols/Synthesized/GeneratedNameKind.cs#L47
            // Stryker disable once Logical,String : the only member name that starts with "<" or ends with ">P" here is the compiler-generated "<name>P" field of a captured primary constructor parameter (backing fields were mapped to their property above).
            testContextMemberNameInScope = testContextMember.Name.StartsWith("<", StringComparison.Ordinal) && testContextMember.Name.EndsWith(">P", StringComparison.Ordinal)
                ? testContextMember.Name.Substring(1, testContextMember.Name.Length - 3)
                : testContextMember.Name;
            testContextState = TestContextState.InScope;
            return true;
        }

        // If we have AssemblyCleanup or ClassCleanup with no parameters, then we *could* have a TestContext in scope.
        // Note that assembly/class cleanup method can optionally have a TestContext parameter, but it is not required.
        // Also, for test methods (parameterized or not), we *could* have a TestContext in scope by adding a property to the test class (or injecting it via constructor).
        ImmutableArray<AttributeData> attributes = method.GetAttributes();
        foreach (AttributeData attribute in attributes)
        {
            if (method.Parameters.IsEmpty &&
                (classCleanupAttributeSymbol.Equals(attribute.AttributeClass, SymbolEqualityComparer.Default) ||
                assemblyCleanupAttributeSymbol.Equals(attribute.AttributeClass, SymbolEqualityComparer.Default)))
            {
                testContextState = TestContextState.CouldBeInScopeAsParameter;
                return true;
            }

            if (attribute.AttributeClass?.Inherits(testMethodAttributeSymbol) == true)
            {
                testContextState = TestContextState.CouldBeInScopeAsProperty;
                return true;
            }
        }

        return false;

        bool IsReadableTestContextMember(ISymbol member)
        {
            if (member.IsStatic || member.Kind is not (SymbolKind.Field or SymbolKind.Property)
                || !testContextSymbol.Equals(member.GetMemberType(), SymbolEqualityComparer.Default))
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(member.ContainingType, method.ContainingType))
            {
                return true;
            }

            if (member is IPropertySymbol property
                && (property.GetMethod is null || !context.Compilation.IsSymbolAccessibleWithin(property.GetMethod, method.ContainingType)))
            {
                return false;
            }

            // The fixer emits an unqualified name, so a nearer declaration can hide an accessible base member.
            return context.Operation.SemanticModel is { } model
                && model.LookupSymbols(context.Operation.Syntax.SpanStart, name: member.Name).Contains(member, SymbolEqualityComparer.Default);
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetTypeAndBaseTypes(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    private static IParameterSymbol? GetCancellationTokenParameterIfCandidateIsValid(IMethodSymbol originalMethod, IMethodSymbol candidateMethod, INamedTypeSymbol cancellationTokenSymbol)
    {
        // Check if the candidate method has all the same parameters as the original method plus a CancellationToken
        ImmutableArray<IParameterSymbol> originalParams = originalMethod.Parameters;
        ImmutableArray<IParameterSymbol> candidateParams = candidateMethod.Parameters;

        // The candidate should have one more parameter (the CancellationToken)
        if (candidateParams.Length != originalParams.Length + 1)
        {
            return null;
        }

        // Check if all original parameters match the first N parameters of the candidate
        for (int i = 0; i < originalParams.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(originalParams[i].Type, candidateParams[i].Type))
            {
                return null;
            }
        }

        // Check if the last parameter is CancellationToken
        IParameterSymbol lastParam = candidateParams[candidateParams.Length - 1];
        return SymbolEqualityComparer.Default.Equals(lastParam.Type, cancellationTokenSymbol) ? lastParam : null;
    }

    internal enum TestContextState
    {
        InScope,
        CouldBeInScopeAsParameter,
        CouldBeInScopeAsProperty,
    }
}
