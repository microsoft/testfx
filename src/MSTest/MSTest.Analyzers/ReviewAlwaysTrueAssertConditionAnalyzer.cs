// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using MSTest.Analyzers.Helpers;
using MSTest.Analyzers.RoslynAnalyzerHelpers;

namespace MSTest.Analyzers;

/// <summary>
/// MSTEST0032: <inheritdoc cref="Resources.ReviewAlwaysTrueAssertConditionAnalyzerTitle"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class ReviewAlwaysTrueAssertConditionAnalyzer : DiagnosticAnalyzer
{
    private static readonly LocalizableResourceString Title = new(nameof(Resources.ReviewAlwaysTrueAssertConditionAnalyzerTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString MessageFormat = new(nameof(Resources.ReviewAlwaysTrueAssertConditionAnalyzerMessageFormat), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableResourceString Description = new(nameof(Resources.ReviewAlwaysTrueAssertConditionAnalyzerDescription), Resources.ResourceManager, typeof(Resources));

    internal static readonly DiagnosticDescriptor Rule = DiagnosticDescriptorHelper.Create(
        DiagnosticIds.ReviewAlwaysTrueAssertConditionAnalyzerRuleId,
        Title,
        MessageFormat,
        Description,
        Category.Design,
        DiagnosticSeverity.Warning,
        // Stryker disable once Boolean : static descriptor initializers run once per process, so per-test mutant activation cannot reach them; release tracking (AnalyzerReleases.*.md) validates the default enablement at build time.
        isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
        = [Rule];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        // Stryker disable once Statement : concurrent execution only lets Roslyn schedule callbacks in parallel; serial analysis reports the same diagnostics.
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);

        context.RegisterCompilationStartAction(context =>
        {
            Compilation compilation = context.Compilation;
            INamedTypeSymbol? assertSymbol = compilation.GetOrCreateTypeByMetadataName(WellKnownTypeNames.MicrosoftVisualStudioTestToolsUnitTestingAssert);
            if (assertSymbol is not null)
            {
                context.RegisterOperationAction(context => AnalyzeOperation(context, assertSymbol), OperationKind.Invocation);
            }
        });
    }

    private static void AnalyzeOperation(OperationAnalysisContext context, INamedTypeSymbol assertSymbol)
    {
        var operation = (IInvocationOperation)context.Operation;
        if (assertSymbol.Equals(operation.TargetMethod.ContainingType, SymbolEqualityComparer.Default) &&
            (IsAlwaysTrue(operation, context.Compilation.Assembly)
                || IsGuaranteedTrueByBranchCondition(operation, assertSymbol)))
        {
            context.ReportDiagnostic(operation.CreateDiagnostic(Rule));
        }
    }

    private static bool IsGuaranteedTrueByBranchCondition(IInvocationOperation operation, INamedTypeSymbol assertSymbol)
    {
        bool? expectedCondition = operation.TargetMethod.Name switch
        {
            "IsTrue" => true,
            "IsFalse" => false,
            _ => null,
        };

        if (expectedCondition is not { } expectedValue
            || operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == AssertConditionAnalyzerHelper.ConditionParameterName)?.Value is not { } assertionCondition
            || !IsLocalOrParameterReference(assertionCondition)
            || !HasOnlyConstantNonConditionArguments(operation))
        {
            return false;
        }

        for (IOperation current = operation; current.Parent is { } parent; current = parent)
        {
            if (parent is not IConditionalOperation conditional)
            {
                continue;
            }

            bool isInTrueBranch = conditional.WhenTrue == current;
            bool isInFalseBranch = conditional.WhenFalse == current;
            if (!isInTrueBranch && !isInFalseBranch)
            {
                continue;
            }

            if (!TryGetBooleanConditionReference(conditional.Condition, out IOperation? branchCondition, out bool conditionIsTrueWhenGuardIsTrue)
                || !IsSingleInvocationBranch(current, operation)
                || !assertionCondition.IsEquivalentReferenceTo(branchCondition))
            {
                continue;
            }

            bool conditionValueInBranch = isInTrueBranch
                ? conditionIsTrueWhenGuardIsTrue
                : !conditionIsTrueWhenGuardIsTrue;
            IOperation? alternativeBranch = isInTrueBranch ? conditional.WhenFalse : conditional.WhenTrue;

            // A trailing Fail, Inconclusive, or throw means the alternative cannot complete as a passing test.
            if (conditionValueInBranch == expectedValue && !EndsWithExplicitFailure(alternativeBranch, assertSymbol))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSingleInvocationBranch(IOperation branch, IInvocationOperation invocation)
    {
        if (branch is IBlockOperation block)
        {
            if (block.Operations.Length != 1)
            {
                return false;
            }

            branch = block.Operations[0];
        }

        return branch is IExpressionStatementOperation { Operation: IInvocationOperation branchInvocation }
            && ReferenceEquals(branchInvocation, invocation);
    }

    private static bool HasOnlyConstantNonConditionArguments(IInvocationOperation operation)
    {
        foreach (IArgumentOperation argument in operation.Arguments)
        {
            if (argument.Parameter?.Name != AssertConditionAnalyzerHelper.ConditionParameterName
                && !argument.Value.ConstantValue.HasValue)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLocalOrParameterReference(IOperation operation)
        => WalkDownImplicitBuiltInConversionsAndParentheses(operation) is (ILocalReferenceOperation or IParameterReferenceOperation);

    private static bool TryGetBooleanConditionReference(IOperation condition, out IOperation? reference, out bool conditionIsTrueWhenGuardIsTrue)
    {
        condition = WalkDownImplicitBuiltInConversionsAndParentheses(condition);
        conditionIsTrueWhenGuardIsTrue = true;
        if (condition is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null } unaryOperation)
        {
            condition = WalkDownImplicitBuiltInConversionsAndParentheses(unaryOperation.Operand);
            conditionIsTrueWhenGuardIsTrue = false;
        }

        reference = condition;

        // Stryker disable once Logical : the branch condition is only used when it is the same local or parameter as the bool assertion condition, so a non-reference or non-bool condition never matches.
        return condition.Type?.SpecialType == SpecialType.System_Boolean
            && condition is (ILocalReferenceOperation or IParameterReferenceOperation);
    }

    private static bool EndsWithExplicitFailure(IOperation? branch, INamedTypeSymbol assertSymbol)
    {
        if (branch is IBlockOperation { Operations.Length: > 0 } block)
        {
            branch = block.Operations[block.Operations.Length - 1];
        }

        return branch is IThrowOperation
            || (branch is IExpressionStatementOperation { Operation: IInvocationOperation invocation }
                && assertSymbol.Equals(invocation.TargetMethod.ContainingType, SymbolEqualityComparer.Default)
                && invocation.TargetMethod.Name is "Fail" or "Inconclusive");
    }

    private static bool IsAlwaysTrue(IInvocationOperation operation, IAssemblySymbol currentAssembly)
        => operation.TargetMethod.Name switch
        {
            "IsTrue" => AssertConditionAnalyzerHelper.GetConditionArgument(operation) is { ConstantValue: { HasValue: true, Value: true } },
            "IsFalse" => AssertConditionAnalyzerHelper.GetConditionArgument(operation) is { ConstantValue: { HasValue: true, Value: false } },
            "AreEqual" => !AssertConditionAnalyzerHelper.HasNonDefaultEqualityComparerArgument(operation)
                && !IsEnumUnderlyingValueContractAssertion(operation)
                && !IsReferencedConstantContractAssertion(operation, currentAssembly)
                && (AssertConditionAnalyzerHelper.GetEqualityStatus(operation, AssertConditionAnalyzerHelper.ExpectedParameterName) == AssertConditionAnalyzerHelper.EqualityStatus.Equal
                    || AssertConditionAnalyzerHelper.HasIdenticalExpectedAndActualWithBuiltInEquality(operation, AssertConditionAnalyzerHelper.ExpectedParameterName)),
            "AreNotEqual" => !AssertConditionAnalyzerHelper.HasNonDefaultEqualityComparerArgument(operation)
                && AssertConditionAnalyzerHelper.GetEqualityStatus(operation, AssertConditionAnalyzerHelper.NotExpectedParameterName) == AssertConditionAnalyzerHelper.EqualityStatus.NotEqual,
            "AreSame" => AssertConditionAnalyzerHelper.HasIdenticalExpectedAndActual(operation, AssertConditionAnalyzerHelper.ExpectedParameterName),
            "IsNull" => AssertConditionAnalyzerHelper.GetValueArgument(operation) is { ConstantValue: { HasValue: true, Value: null } },
            "IsNotNull" => AssertConditionAnalyzerHelper.GetValueArgument(operation) is { } valueArgumentOperation && AssertConditionAnalyzerHelper.IsNotNullableType(valueArgumentOperation),
            _ => false,
        };

    // Detects assertions comparing a literal with a const field from another assembly, in either argument order,
    // such as Assert.AreEqual(12, Protocol.HeaderVersion), which can pin the dependency's contract.
    private static bool IsReferencedConstantContractAssertion(IInvocationOperation operation, IAssemblySymbol currentAssembly)
        => IsSymmetricAssertionPair(operation, IsContractLiteral, argument => IsReferencedConstant(argument, currentAssembly));

    // Stryker disable once Linq : only reached for Assert.AreEqual, whose overloads always declare both expected and actual parameters, so First never throws here.
    private static bool IsSymmetricAssertionPair(IInvocationOperation operation, Func<IOperation, bool> first, Func<IOperation, bool> second)
        => operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == AssertConditionAnalyzerHelper.ExpectedParameterName)?.Value is { } expectedArgument
            && operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == AssertConditionAnalyzerHelper.ActualParameterName)?.Value is { } actualArgument
            && ((first(expectedArgument) && second(actualArgument))
                || (second(expectedArgument) && first(actualArgument)));

    private static bool IsContractLiteral(IOperation operation)
        => WalkDownImplicitBuiltInConversionsAndParentheses(operation) switch
        {
            ILiteralOperation => true,
            IUnaryOperation { OperatorKind: UnaryOperatorKind.Plus or UnaryOperatorKind.Minus, OperatorMethod: null, Operand: { } operand } => IsContractLiteral(operand),
            _ => false,
        };

    private static bool IsReferencedConstant(IOperation operation, IAssemblySymbol currentAssembly)
        // A literal anchors a dependency's contract independently of its current value. Constants compiled
        // into the test assembly (including linked source) intentionally remain diagnostic.
        => WalkDownImplicitBuiltInConversionsAndParentheses(operation) is IFieldReferenceOperation { Field: { IsConst: true, Type.TypeKind: not TypeKind.Enum } field }
            && !SymbolEqualityComparer.Default.Equals(field.ContainingAssembly, currentAssembly);

    private static IOperation WalkDownImplicitBuiltInConversionsAndParentheses(IOperation operation)
        => operation switch
        {
            IConversionOperation { IsImplicit: true, Conversion.IsUserDefined: false } conversion => WalkDownImplicitBuiltInConversionsAndParentheses(conversion.Operand),
            IParenthesizedOperation parenthesizedOperation => WalkDownImplicitBuiltInConversionsAndParentheses(parenthesizedOperation.Operand),
            _ => operation,
        };

    private static bool IsEnumUnderlyingValueContractAssertion(IInvocationOperation operation)
        => IsSymmetricAssertionPair(operation, IsNumericLiteral, IsEnumMemberConvertedToUnderlyingType);

    private static bool IsNumericLiteral(IOperation operation)
        => WalkDownImplicitConversionsAndParentheses(operation) switch
        {
            ILiteralOperation { Type.SpecialType: var specialType } => IsIntegralNumericType(specialType),
            IUnaryOperation { OperatorKind: UnaryOperatorKind.Plus or UnaryOperatorKind.Minus, Operand: { } operand } => IsNumericLiteral(operand),
            _ => false,
        };

    // C# integer literals are always typed as int, uint, long, or ulong; narrower types only appear through conversions.
    private static bool IsIntegralNumericType(SpecialType specialType)
        => specialType is SpecialType.System_Int32
            or SpecialType.System_UInt32
            or SpecialType.System_Int64
            or SpecialType.System_UInt64;

    private static bool IsEnumMemberConvertedToUnderlyingType(IOperation operation)
    {
        operation = WalkDownImplicitConversionsAndParentheses(operation);
        if (operation is not IConversionOperation
            {
                IsImplicit: false,
                Type: { } convertedType,
                Operand: { } operand,
            })
        {
            return false;
        }

        operand = WalkDownImplicitConversionsAndParentheses(operand);
        return GetEnumUnderlyingType(operand) is { } underlyingType
            && SymbolEqualityComparer.Default.Equals(convertedType, underlyingType);
    }

    private static ITypeSymbol? GetEnumUnderlyingType(IOperation operation)
        => operation is IFieldReferenceOperation { Field: { HasConstantValue: true, ContainingType: { TypeKind: TypeKind.Enum } enumType } }
            ? enumType.EnumUnderlyingType
            : null;

    private static IOperation WalkDownImplicitConversionsAndParentheses(IOperation operation)
        => operation switch
        {
            IConversionOperation { IsImplicit: true } conversion => WalkDownImplicitConversionsAndParentheses(conversion.Operand),
            IParenthesizedOperation parenthesizedOperation => WalkDownImplicitConversionsAndParentheses(parenthesizedOperation.Operand),
            _ => operation,
        };
}
