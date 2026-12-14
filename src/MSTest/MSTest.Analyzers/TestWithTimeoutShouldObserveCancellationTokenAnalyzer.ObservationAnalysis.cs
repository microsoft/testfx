// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Analyzer.Utilities.Extensions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace MSTest.Analyzers;

public sealed partial class TestWithTimeoutShouldObserveCancellationTokenAnalyzer
{
    /// <summary>
    /// Decides whether operations observe the test cancellation token, tracking where token values come from so that
    /// unrelated tokens (for example <c>CancellationToken.None</c> or a new <c>CancellationTokenSource</c>) do not count.
    /// </summary>
    private sealed partial class ObservationAnalysis
    {
        private readonly IMethodSymbol _method;
        private readonly INamedTypeSymbol _testContextSymbol;
        private readonly INamedTypeSymbol _cancellationTokenSymbol;
        private readonly INamedTypeSymbol? _cancellationTokenSourceSymbol;
        private readonly HashSet<ILocalSymbol> _localsCarryingTestToken = [with(SymbolEqualityComparer.Default)];
        private readonly HashSet<TextSpan> _knownUnrelatedParameterReads = [];
        private readonly HashSet<TextSpan> _possibleRefOrOutTokenReads = [];

        public ObservationAnalysis(
            IMethodSymbol method,
            INamedTypeSymbol testContextSymbol,
            INamedTypeSymbol cancellationTokenSymbol,
            INamedTypeSymbol? cancellationTokenSourceSymbol)
        {
            _method = method;
            _testContextSymbol = testContextSymbol;
            _cancellationTokenSymbol = cancellationTokenSymbol;
            _cancellationTokenSourceSymbol = cancellationTokenSourceSymbol;
        }

        public void ComputeLocalsCarryingTestToken(ImmutableArray<IOperation> operations)
        {
            var localAssignments = new List<(ILocalSymbol Local, IOperation Value)>();
            foreach (IOperation operation in operations)
            {
                switch (operation)
                {
                    case IVariableDeclaratorOperation { Initializer.Value: { } value } declarator:
                        localAssignments.Add((declarator.Symbol, value));
                        break;
                    case IAssignmentOperation { Target: ILocalReferenceOperation target, Value: { } value }:
                        localAssignments.Add((target.Local, value));
                        break;
                }
            }

            // Iterate to a fixed point so that chains such as 'var source = TestContext.CancellationTokenSource; var token = source.Token;' are tracked.
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach ((ILocalSymbol local, IOperation value) in localAssignments)
                {
                    if (!_localsCarryingTestToken.Contains(local)
                        && value.DescendantsAndSelf().Any(ObservesCancellation))
                    {
                        _localsCarryingTestToken.Add(local);
                        changed = true;
                    }
                }
            }
        }

        public bool ObservesCancellation(IOperation operation)
            => operation switch
            {
                // Handing the TestContext to a helper lets the helper observe its token.
                IArgumentOperation { Value: { Type: { } argumentType } argumentValue }
                    when argumentType.Inherits(_testContextSymbol)
                        && (!argumentValue.ConstantValue.HasValue || argumentValue.ConstantValue.Value is not null)
                        && !IsInsideNameOf(operation)
                        && !IsWriteOnlyReference(argumentValue) => true,
                ILocalReferenceOperation or IParameterReferenceOperation or IMemberReferenceOperation or IInvocationOperation or IAwaitOperation or IArrayElementReferenceOperation
                    when IsTokenType(operation.Type) && !IsInsideNameOf(operation) && !IsWriteOnlyReference(operation) => CarriesTestToken(operation),
                _ => false,
            };

        private static bool IsWriteOnlyReference(IOperation operation)
        {
            while (operation.Parent is IConversionOperation or IParenthesizedOperation or IDeclarationExpressionOperation)
            {
                operation = operation.Parent;
            }

            return operation.Parent switch
            {
                ISimpleAssignmentOperation assignment when ReferenceEquals(assignment.Target, operation) => true,
                IArgumentOperation { Parameter.RefKind: RefKind.Out } argument when ReferenceEquals(argument.Value, operation) => true,
                _ => false,
            };
        }

        private static bool IsInsideNameOf(IOperation operation)
        {
            for (IOperation? parent = operation.Parent; parent is not null; parent = parent.Parent)
            {
                if (parent is INameOfOperation)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsTokenType(ITypeSymbol? type)
            => type is not null
                && (SymbolEqualityComparer.Default.Equals(type, _cancellationTokenSymbol)
                    || (_cancellationTokenSourceSymbol is not null && type.Inherits(_cancellationTokenSourceSymbol)));

        private bool CarriesTestToken(IOperation? operation)
            => operation switch
            {
                null => false,
                IConversionOperation conversion => CarriesTestToken(conversion.Operand),

                // default(CancellationToken) is never canceled.
                IDefaultValueOperation => false,

                // Only token values are tracked precisely; other locals (for example helper objects) may expose the test token.
                ILocalReferenceOperation localReference
                    => !IsTokenType(localReference.Type)
                        || _localsCarryingTestToken.Contains(localReference.Local)
                        || _possibleRefOrOutTokenReads.Contains(localReference.Syntax.Span),

                // MSTest can inject the test token into an omitted trailing by-value CancellationToken parameter.
                IParameterReferenceOperation parameterReference
                    => !IsTokenType(parameterReference.Type)
                        || (SymbolEqualityComparer.Default.Equals(parameterReference.Type, _cancellationTokenSymbol)
                            && SymbolEqualityComparer.Default.Equals(parameterReference.Parameter.ContainingSymbol, _method)
                            && parameterReference.Parameter.Ordinal == _method.Parameters.Length - 1
                            && parameterReference.Parameter.RefKind == RefKind.None
                            && !_knownUnrelatedParameterReads.Contains(parameterReference.Syntax.Span)),

                // CancellationToken.None is never canceled.
                IPropertyReferenceOperation { Property: { IsStatic: true, Name: "None" } property }
                    when SymbolEqualityComparer.Default.Equals(property.ContainingType, _cancellationTokenSymbol) => false,

                IMemberReferenceOperation memberReference => memberReference.Instance switch
                {
                    // Static members and members of the test class (for example a token linked in TestInitialize) may carry the test token.
                    null or IInstanceReferenceOperation => true,
                    { Type: { } instanceType } when instanceType.Inherits(_testContextSymbol) => true,
                    { } memberInstance => CarriesTestToken(memberInstance),
                },

                // Callers visit argument descendants separately; only the receiver needs recursive provenance.
                IInvocationOperation invocation
                    => !IsTokenType(invocation.TargetMethod.ContainingType)
                        || CarriesTestToken(invocation.Instance),

                // A new CancellationTokenSource is unrelated unless its separately visited arguments carry the test token.
                IObjectCreationOperation objectCreation
                    => !IsTokenType(objectCreation.Type),

                // Unknown provenance (for example a conditional or awaited value): assume the token may be the test token.
                _ => true,
            };
    }
}
