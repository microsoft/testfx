// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities;
using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using MSTest.Analyzers.Helpers;

namespace MSTest.Analyzers;

public sealed partial class UseProperAssertMethodsAnalyzer
{
    private static void AnalyzeIsTrueOrIsFalseInvocation(OperationAnalysisContext context, IOperation conditionArgument, bool isTrueInvocation, INamedTypeSymbol assertTypeSymbol, INamedTypeSymbol objectTypeSymbol, INamedTypeSymbol? enumerableTypeSymbol, INamedTypeSymbol? iComparableOfTSymbol, INamedTypeSymbol? iDictionaryTypeSymbol)
    {
        // Stryker disable once Statement,String : Debug-only assertion of an invariant; it has no effect on analyzer results.
        RoslynDebug.Assert(context.Operation is IInvocationOperation, "Expected IInvocationOperation.");

        var assertion = (IInvocationOperation)context.Operation;
        if (assertion.Arguments.TakeWhile(argument => argument.Parameter?.Ordinal != 0)
            .Any(argument => !argument.IsImplicit && !argument.Value.ConstantValue.HasValue))
        {
            return;
        }

        NullCheckStatus nullCheckStatus = RecognizeNullCheck(conditionArgument, objectTypeSymbol, out SyntaxNode? expressionUnderTest, out ITypeSymbol? typeOfExpressionUnderTest);

        // In this code path, we will be suggesting the use of IsNull/IsNotNull.
        // These assert methods only have an "object" overload.
        // For example, pointer types cannot be converted to object.
        if (nullCheckStatus != NullCheckStatus.Unknown &&
            CanUseTypeAsObject(context.Compilation, typeOfExpressionUnderTest))
        {
            // Stryker disable once Statement,String : Debug-only assertion of an invariant; it has no effect on analyzer results.
            RoslynDebug.Assert(expressionUnderTest is not null, $"Unexpected null for '{nameof(expressionUnderTest)}'.");
            // Stryker disable once Statement,String : Debug-only assertion of an invariant; it has no effect on analyzer results.
            RoslynDebug.Assert(nullCheckStatus is NullCheckStatus.IsNull or NullCheckStatus.IsNotNull, "Unexpected NullCheckStatus value.");
            bool shouldUseIsNull = isTrueInvocation
                ? nullCheckStatus == NullCheckStatus.IsNull
                : nullCheckStatus == NullCheckStatus.IsNotNull;

            // Here, the codefix will want to switch something like Assert.IsTrue(x == null) with Assert.IsNull(x)
            // This is the "simple" mode.

            // The message is: Use 'Assert.{0}' instead of 'Assert.{1}'.
            string properAssertMethod = shouldUseIsNull ? "IsNull" : "IsNotNull";

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeSimple);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), expressionUnderTest.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        // Check for type patterns: x is T, x is not T
        TypeCheckStatus typeCheckStatus = RecognizeTypeCheck(context.Compilation, conditionArgument, out SyntaxNode? typeCheckValueExpr);
        if (typeCheckStatus != TypeCheckStatus.Unknown)
        {
            string properAssertMethod = (typeCheckStatus == TypeCheckStatus.IsType) == isTrueInvocation
                ? "IsInstanceOfType"
                : "IsNotInstanceOfType";

            bool hasCompatibleAssertion = properAssertMethod == "IsInstanceOfType"
                ? HasCompatibleTypeAssertion(assertTypeSymbol, assertion.Arguments.Any(argument => argument.Parameter?.Ordinal == 1 && !argument.IsImplicit))
                : HasCompatibleAssertion(assertTypeSymbol, properAssertMethod, arity: 1, SpecialType.System_Object);

            if (!CanRewriteTypeAssertion(assertion) || !hasCompatibleAssertion)
            {
                return;
            }

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeSimpleWithTypeArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), typeCheckValueExpr!.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        // Check for reference equality: object.ReferenceEquals(a, b)
        if (RecognizeReferenceEqualsCheck(context.Compilation, conditionArgument, out SyntaxNode? referenceEqualsFirstExpr, out SyntaxNode? referenceEqualsSecondExpr))
        {
            string properAssertMethod = isTrueInvocation ? "AreSame" : "AreNotSame";

            if (!CanRewriteNewAssertion(assertion) ||
                !CanRewriteReferenceEqualsWithoutReorderingEffects(conditionArgument) ||
                !HasCompatibleSameAssertion(assertTypeSymbol, properAssertMethod))
            {
                return;
            }

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), referenceEqualsFirstExpr.GetLocation(), referenceEqualsSecondExpr.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        // Check for regular expression matches: Regex.IsMatch(input, pattern), regex.IsMatch(input)
        if (RecognizeRegexIsMatchCheck(conditionArgument, out SyntaxNode? regexPatternExpr, out SyntaxNode? regexInputExpr))
        {
            string properAssertMethod = isTrueInvocation ? "MatchesRegex" : "DoesNotMatchRegex";

            if (!CanRewriteNewAssertion(assertion) ||
                !CanRewriteRegexWithoutReorderingEffects(assertion, conditionArgument) ||
                !HasCompatibleRegexAssertion(assertTypeSymbol, properAssertMethod, (IInvocationOperation)conditionArgument))
            {
                return;
            }

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), regexPatternExpr.GetLocation(), regexInputExpr.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));

            // Stryker disable once Statement : A Regex.IsMatch call matches none of the remaining LINQ, string, collection, count, comparison or equality checks.
            return;
        }

        // Check for 'collection.All(x => x is T)' that can use AreAllOfType<T>
        if (isTrueInvocation &&
            TryRecognizeAllOfTypeCheck(assertion, conditionArgument, enumerableTypeSymbol, assertTypeSymbol, out SyntaxNode? allOfTypeCollectionExpr, out SyntaxNode? allOfTypeCheckExpr))
        {
            const string properAssertMethod = "AreAllOfType";
            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeSimpleWithTypeArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), allOfTypeCollectionExpr.GetLocation(), allOfTypeCheckExpr.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                "IsTrue"));
            return;
        }

        // Check for LINQ predicate patterns that suggest Contains/DoesNotContain
        LinqPredicateCheckStatus linqStatus = RecognizeLinqPredicateCheck(
            conditionArgument,
            enumerableTypeSymbol,
            out SyntaxNode? linqCollectionExpr,
            out SyntaxNode? predicateExpr,
            out _);

        bool useContainsOnly = isTrueInvocation &&
            linqStatus == LinqPredicateCheckStatus.All &&
            CanRewriteAllWithoutReorderingEffects((IInvocationOperation)context.Operation, conditionArgument) &&
            assertTypeSymbol.GetMembers("ContainsOnly").OfType<IMethodSymbol>().Any(method =>
                method.IsStatic &&
                method.DeclaredAccessibility == Accessibility.Public &&
                method.Arity == 1 &&
                method.Parameters.Length >= 2 &&
                method.Parameters[0].Type is INamedTypeSymbol { Name: "Func", Arity: 2 } predicateType &&
                predicateType.TypeArguments[1].SpecialType == SpecialType.System_Boolean &&
                method.Parameters[1].Type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);

        if ((linqStatus is LinqPredicateCheckStatus.Any or LinqPredicateCheckStatus.WhereAny || useContainsOnly) &&
            linqCollectionExpr is not null && predicateExpr is not null)
        {
            string properAssertMethod = useContainsOnly ? "ContainsOnly" : isTrueInvocation ? "Contains" : "DoesNotContain";

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), predicateExpr.GetLocation(), linqCollectionExpr.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        // Check for string method patterns: myString.StartsWith/EndsWith/Contains(...)
        StringMethodCheckStatus stringMethodStatus = RecognizeStringMethodCheck(conditionArgument, out SyntaxNode? stringExpr, out SyntaxNode? substringExpr);
        if (stringMethodStatus != StringMethodCheckStatus.Unknown)
        {
            // Handle both IsTrue and IsFalse cases with string methods
            string properAssertMethod = stringMethodStatus switch
            {
                StringMethodCheckStatus.StartsWith => isTrueInvocation ? "StartsWith" : "DoesNotStartWith",
                StringMethodCheckStatus.EndsWith => isTrueInvocation ? "EndsWith" : "DoesNotEndWith",
                StringMethodCheckStatus.Contains => isTrueInvocation ? "Contains" : "DoesNotContain",
                // Stryker disable once String : The message of an unreachable defensive exception is not observable.
                _ => throw new InvalidOperationException("Unexpected StringMethodCheckStatus value."),
            };

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), substringExpr!.GetLocation(), stringExpr!.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        // Check for collection method patterns: myCollection.Contains(...)
        CollectionCheckStatus collectionMethodStatus = RecognizeCollectionMethodCheck(conditionArgument, objectTypeSymbol, enumerableTypeSymbol, iDictionaryTypeSymbol, out SyntaxNode? collectionExpr, out SyntaxNode? itemExpr, out SyntaxNode? comparerExpr);
        if (collectionMethodStatus != CollectionCheckStatus.Unknown)
        {
            if (collectionMethodStatus == CollectionCheckStatus.Contains)
            {
                string properAssertMethod = isTrueInvocation ? "Contains" : "DoesNotContain";

                ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
                properties.Add(ProperAssertMethodNameKey, properAssertMethod);
                properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
                context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                    Rule,
                    additionalLocations: [conditionArgument.Syntax.GetLocation(), itemExpr!.GetLocation(), collectionExpr!.GetLocation()],
                    properties: properties.ToImmutable(),
                    properAssertMethod,
                    isTrueInvocation ? "IsTrue" : "IsFalse"));
                return;
            }

            if (collectionMethodStatus == CollectionCheckStatus.ContainsWithComparer)
            {
                string properAssertMethod = isTrueInvocation ? "Contains" : "DoesNotContain";

                ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
                properties.Add(ProperAssertMethodNameKey, properAssertMethod);
                properties.Add(CodeFixModeKey, CodeFixModeAddTwoArguments);
                context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                    Rule,
                    additionalLocations: [conditionArgument.Syntax.GetLocation(), itemExpr!.GetLocation(), collectionExpr!.GetLocation(), comparerExpr!.GetLocation()],
                    properties: properties.ToImmutable(),
                    properAssertMethod,
                    isTrueInvocation ? "IsTrue" : "IsFalse"));
                return;
            }
        }

        // Check for collection emptiness patterns: myCollection.Count > 0, myCollection.Count != 0, or myCollection.Count == 0
        CountCheckStatus countStatus = RecognizeCountCheck(conditionArgument, objectTypeSymbol, enumerableTypeSymbol, out SyntaxNode? collectionEmptinessExpr);
        if (countStatus != CountCheckStatus.Unknown)
        {
            string properAssertMethod = countStatus switch
            {
                CountCheckStatus.IsEmpty => isTrueInvocation ? "IsEmpty" : "IsNotEmpty",
                CountCheckStatus.HasCount => isTrueInvocation ? "IsNotEmpty" : "IsEmpty",
                _ => throw ApplicationStateGuard.Unreachable(),
            };

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeSimple);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), collectionEmptinessExpr!.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        // Special-case: enumerable.Count(predicate) > 0 → Assert.Contains(predicate, enumerable)
        if (conditionArgument is IBinaryOperation binaryOp &&
            binaryOp.OperatorKind == BinaryOperatorKind.GreaterThan &&
            binaryOp.RightOperand.ConstantValue.HasValue &&
            binaryOp.RightOperand.ConstantValue.Value is int intValue &&
            intValue == 0)
        {
            // Use RecognizeLinqPredicateCheck to properly validate LINQ Count method
            LinqPredicateCheckStatus countLinqStatus = RecognizeLinqPredicateCheck(
                binaryOp.LeftOperand,
                enumerableTypeSymbol,
                out SyntaxNode? countCollectionExpr,
                out SyntaxNode? countPredicateExpr,
                out _);

            // Stryker disable once Logical : The left operand is compared to an int, so it cannot be a bool-returning All/Any/WhereAny call; every other status leaves both nodes null.
            if ((countLinqStatus is LinqPredicateCheckStatus.Count or LinqPredicateCheckStatus.WhereCount) &&
                countCollectionExpr is not null &&
                countPredicateExpr is not null)
            {
                string properAssertMethod = isTrueInvocation ? "Contains" : "DoesNotContain";

                ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
                properties.Add(ProperAssertMethodNameKey, properAssertMethod);
                properties.Add(CodeFixModeKey, CodeFixModeAddArgument);

                context.ReportDiagnostic(
                    context.Operation.CreateDiagnostic(
                        Rule,
                        additionalLocations: [conditionArgument.Syntax.GetLocation(), countPredicateExpr.GetLocation(), countCollectionExpr.GetLocation()],
                        properties: properties.ToImmutable(),
                        properAssertMethod,
                        isTrueInvocation ? "IsTrue" : "IsFalse"));

                return;
            }
        }

        // Check for inclusive range patterns: lo <= x && x <= hi
        if (isTrueInvocation &&
            TryRecognizeRangeCheck(context.Compilation, assertion, conditionArgument, objectTypeSymbol, assertTypeSymbol, out SyntaxNode? rangeMinExpr, out SyntaxNode? rangeMaxExpr, out SyntaxNode? rangeValueExpr))
        {
            const string properAssertMethod = "IsInRange";
            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddTwoArguments);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), rangeMinExpr.GetLocation(), rangeMaxExpr.GetLocation(), rangeValueExpr.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                "IsTrue"));
            return;
        }

        // Check for comparison patterns: a > b, a >= b, a < b, a <= b
        ComparisonCheckStatus comparisonStatus = RecognizeComparisonCheck(conditionArgument, objectTypeSymbol, iComparableOfTSymbol, out SyntaxNode? leftExpr, out SyntaxNode? rightExpr);
        if (comparisonStatus != ComparisonCheckStatus.Unknown &&
            TryRecognizeSignCheck(assertion, conditionArgument, comparisonStatus, isTrueInvocation, assertTypeSymbol, out string? signAssertMethod, out SyntaxNode? signValueExpr))
        {
            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, signAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeSimple);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), signValueExpr.GetLocation()],
                properties: properties.ToImmutable(),
                signAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
            return;
        }

        if (comparisonStatus != ComparisonCheckStatus.Unknown)
        {
            string properAssertMethod = (isTrueInvocation, comparisonStatus) switch
            {
                (true, ComparisonCheckStatus.GreaterThan) => "IsGreaterThan",
                (true, ComparisonCheckStatus.GreaterThanOrEqual) => "IsGreaterThanOrEqualTo",
                (true, ComparisonCheckStatus.LessThan) => "IsLessThan",
                (true, ComparisonCheckStatus.LessThanOrEqual) => "IsLessThanOrEqualTo",
                (false, ComparisonCheckStatus.GreaterThan) => "IsLessThanOrEqualTo",
                (false, ComparisonCheckStatus.GreaterThanOrEqual) => "IsLessThan",
                (false, ComparisonCheckStatus.LessThan) => "IsGreaterThanOrEqualTo",
                (false, ComparisonCheckStatus.LessThanOrEqual) => "IsGreaterThan",
                // Stryker disable once String : The message of an unreachable defensive exception is not observable.
                _ => throw new InvalidOperationException("Unexpected ComparisonCheckStatus value."),
            };

            // For Assert.IsGreaterThan, IsLessThan etc., the method signature is (lowerBound, value) or (upperBound, value)
            // So for a > b -> Assert.IsGreaterThan(b, a) where b is the lower bound and a is the value
            // For a < b -> Assert.IsLessThan(b, a) where b is the upper bound and a is the value
            SyntaxNode? firstArg, secondArg;
            switch ((isTrueInvocation, comparisonStatus))
            {
                // a > b -> IsGreaterThan(b, a)
                case (true, ComparisonCheckStatus.GreaterThan):
                // a >= b -> IsGreaterThanOrEqualTo(b, a)
                case (true, ComparisonCheckStatus.GreaterThanOrEqual):
                // !(a < b) -> IsGreaterThanOrEqualTo(b, a)
                case (false, ComparisonCheckStatus.LessThan):
                // !(a <= b) -> IsGreaterThan(b, a)
                case (false, ComparisonCheckStatus.LessThanOrEqual):
                    firstArg = rightExpr;  // b becomes first arg (lower bound)
                    secondArg = leftExpr;  // a becomes second arg (value)
                    break;
                // a < b -> IsLessThan(b, a)
                case (true, ComparisonCheckStatus.LessThan):
                // a <= b -> IsLessThanOrEqualTo(b, a)
                case (true, ComparisonCheckStatus.LessThanOrEqual):
                // !(a > b) -> IsLessThanOrEqualTo(b, a)
                case (false, ComparisonCheckStatus.GreaterThan):
                // !(a >= b) -> IsLessThan(b, a)
                case (false, ComparisonCheckStatus.GreaterThanOrEqual):
                    firstArg = rightExpr;  // b becomes first arg (upper bound)
                    secondArg = leftExpr;  // a becomes second arg (value)
                    break;

                default:
                    // Stryker disable once String : The message of an unreachable defensive exception is not observable.
                    throw new InvalidOperationException("Unexpected comparison case.");
            }

            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), firstArg!.GetLocation(), secondArg!.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));

            // Stryker disable once Statement : A relational comparison is never also recognized by the remaining equality check.
            return;
        }

        EqualityCheckStatus equalityCheckStatus = RecognizeEqualityCheck(conditionArgument, objectTypeSymbol, out SyntaxNode? toBecomeExpected, out SyntaxNode? toBecomeActual, out ITypeSymbol? leftType, out ITypeSymbol? rightType);
        if (equalityCheckStatus != EqualityCheckStatus.Unknown &&
            CanUseTypeAsObject(context.Compilation, leftType) &&
            CanUseTypeAsObject(context.Compilation, rightType))
        {
            // Stryker disable once Statement,String : Debug-only assertion of an invariant; it has no effect on analyzer results.
            RoslynDebug.Assert(toBecomeExpected is not null, $"Unexpected null for '{nameof(toBecomeExpected)}'.");
            // Stryker disable once Statement,String : Debug-only assertion of an invariant; it has no effect on analyzer results.
            RoslynDebug.Assert(toBecomeActual is not null, $"Unexpected null for '{nameof(toBecomeActual)}'.");
            // Stryker disable once Statement,String : Debug-only assertion of an invariant; it has no effect on analyzer results.
            RoslynDebug.Assert(equalityCheckStatus is EqualityCheckStatus.Equals or EqualityCheckStatus.NotEquals, "Unexpected EqualityCheckStatus value.");
            bool shouldUseAreEqual = isTrueInvocation
                ? equalityCheckStatus == EqualityCheckStatus.Equals
                : equalityCheckStatus == EqualityCheckStatus.NotEquals;

            // Here, the codefix will want to switch something like Assert.IsTrue(x == y) with Assert.AreEqual(x, y)
            // This is the "add argument" mode.

            // The message is: Use 'Assert.{0}' instead of 'Assert.{1}'.
            string properAssertMethod = shouldUseAreEqual ? "AreEqual" : "AreNotEqual";
            ImmutableDictionary<string, string?>.Builder properties = ImmutableDictionary.CreateBuilder<string, string?>();
            properties.Add(ProperAssertMethodNameKey, properAssertMethod);
            properties.Add(CodeFixModeKey, CodeFixModeAddArgument);
            context.ReportDiagnostic(context.Operation.CreateDiagnostic(
                Rule,
                additionalLocations: [conditionArgument.Syntax.GetLocation(), toBecomeExpected.GetLocation(), toBecomeActual.GetLocation()],
                properties: properties.ToImmutable(),
                properAssertMethod,
                isTrueInvocation ? "IsTrue" : "IsFalse"));
        }
    }

    private static bool CanRewriteAllWithoutReorderingEffects(IInvocationOperation assertion, IOperation condition)
        => condition is IInvocationOperation all &&
            TryGetArgumentForParameterOrdinal(all, 0, out IArgumentOperation? collection) &&
            TryGetArgumentForParameterOrdinal(all, 1, out IArgumentOperation? predicate) &&
            IsStablePredicateAssertionInput(collection.Value) &&
            IsStablePredicateAssertionInput(predicate.Value) &&
            assertion.Arguments.All(argument =>
                argument.Parameter?.Ordinal == 0 ||
                argument.IsImplicit ||
                (argument.Parameter?.Ordinal == 1 && argument.Value.ConstantValue.HasValue));

    private static bool IsStablePredicateAssertionInput(IOperation operation)
        => operation switch
        {
            IConversionOperation conversion => conversion.OperatorMethod is null && IsStablePredicateAssertionInput(conversion.Operand),
            IDelegateCreationOperation creation => IsStablePredicateAssertionInput(creation.Target),
            IAnonymousFunctionOperation or ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation => true,
            IMethodReferenceOperation method => method.Instance is null || IsStablePredicateAssertionInput(method.Instance),
            IFieldReferenceOperation field => !field.Field.IsStatic && field.Field.IsReadOnly && (field.Instance is null || IsStablePredicateAssertionInput(field.Instance)),
            _ => operation.ConstantValue.HasValue,
        };
}
