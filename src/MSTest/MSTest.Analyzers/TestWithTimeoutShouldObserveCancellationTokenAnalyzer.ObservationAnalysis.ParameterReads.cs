// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace MSTest.Analyzers;

public sealed partial class TestWithTimeoutShouldObserveCancellationTokenAnalyzer
{
    private sealed partial class ObservationAnalysis
    {
        public void ComputeKnownUnrelatedParameterReads(ImmutableArray<IOperation> operations, CancellationToken cancellationToken)
        {
            if (_method.Parameters.IsEmpty
                || _method.Parameters[^1] is not { RefKind: RefKind.None } parameter
                || !SymbolEqualityComparer.Default.Equals(parameter.Type, _cancellationTokenSymbol)
                || !operations.OfType<ISimpleAssignmentOperation>().Any(assignment =>
                    assignment.Target is IParameterReferenceOperation target
                    && SymbolEqualityComparer.Default.Equals(target.Parameter, parameter)
                    && IsDefinitelyUnrelatedToken(assignment.Value))
                || operations.Any(operation => operation is ITryOperation)
                || operations.OfType<IParameterReferenceOperation>().Any(reference =>
                    SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter) && HasUncertainParameterFlow(reference)))
            {
                return;
            }

            IOperation root = operations[0];
            while (root.Parent is { } parent)
            {
                root = parent;
            }

            ControlFlowGraph? graph = root switch
            {
                IMethodBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
                IBlockOperation block => ControlFlowGraph.Create(block, cancellationToken),
                _ => null,
            };
            if (graph is null)
            {
                // Stryker disable once Statement : the operation block of an ordinary method always has a method body or block root.
                return;
            }

            bool?[] incoming = new bool?[graph.Blocks.Length];
            var pending = new Queue<BasicBlock>();
            var mayCarryByLocation = new Dictionary<TextSpan, bool>();
            incoming[0] = true;
            pending.Enqueue(graph.Blocks[0]);
            while (pending.Count > 0)
            {
                BasicBlock block = pending.Dequeue();
                bool mayCarry = incoming[block.Ordinal]!.Value;
                foreach (IOperation operation in block.Operations)
                {
                    TrackParameterReads(operation, parameter, ref mayCarry, mayCarryByLocation);
                }

                if (block.BranchValue is { } branchValue)
                {
                    TrackParameterReads(branchValue, parameter, ref mayCarry, mayCarryByLocation);
                }

                Propagate(block.FallThroughSuccessor?.Destination, mayCarry);
                Propagate(block.ConditionalSuccessor?.Destination, mayCarry);
            }

            foreach (KeyValuePair<TextSpan, bool> entry in mayCarryByLocation)
            {
                if (!entry.Value)
                {
                    _knownUnrelatedParameterReads.Add(entry.Key);
                }
            }

            void Propagate(BasicBlock? destination, bool mayCarry)
            {
                if (destination is null || !destination.IsReachable)
                {
                    return;
                }

                bool? previous = incoming[destination.Ordinal];
                bool combined = previous.GetValueOrDefault() || mayCarry;
                if (previous is null || previous.Value != combined)
                {
                    incoming[destination.Ordinal] = combined;
                    pending.Enqueue(destination);
                }
            }
        }

        private static bool HasUncertainParameterFlow(IParameterReferenceOperation reference)
        {
            IOperation child = reference;
            for (IOperation? parent = reference.Parent; parent is not null; child = parent, parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation
                    or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
                    or IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None }
                    || (parent is IDeconstructionAssignmentOperation deconstruction && ReferenceEquals(deconstruction.Target, child)))
                {
                    return true;
                }
            }

            return false;
        }

        private void TrackParameterReads(
            IOperation operation,
            IParameterSymbol parameter,
            ref bool mayCarry,
            Dictionary<TextSpan, bool> mayCarryByLocation)
        {
            if (operation is ISimpleAssignmentOperation { Target: IParameterReferenceOperation target } assignment
                && SymbolEqualityComparer.Default.Equals(target.Parameter, parameter))
            {
                TrackParameterReads(assignment.Value, parameter, ref mayCarry, mayCarryByLocation);
                if (IsDefinitelyUnrelatedToken(assignment.Value))
                {
                    mayCarry = false;
                }
                else if (assignment.Value is not IParameterReferenceOperation value
                    || !SymbolEqualityComparer.Default.Equals(value.Parameter, parameter))
                {
                    mayCarry = true;
                }

                return;
            }

            if (operation is IParameterReferenceOperation reference
                && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter))
            {
                TextSpan location = reference.Syntax.Span;
                mayCarryByLocation[location] = mayCarryByLocation.TryGetValue(location, out bool previous) ? previous || mayCarry : mayCarry;
                return;
            }

            foreach (IOperation child in operation.ChildOperations)
            {
                TrackParameterReads(child, parameter, ref mayCarry, mayCarryByLocation);
            }
        }

        private bool IsDefinitelyUnrelatedToken(IOperation value)
        {
            while (value is IConversionOperation or IParenthesizedOperation)
            {
                value = value is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)value).Operand;
            }

            return value switch
            {
                IDefaultValueOperation => true,
                IPropertyReferenceOperation { Property: { IsStatic: true, Name: "None" } property }
                    => SymbolEqualityComparer.Default.Equals(property.ContainingType, _cancellationTokenSymbol),
                IObjectCreationOperation creation
                    => SymbolEqualityComparer.Default.Equals(creation.Type, _cancellationTokenSymbol),
                IPropertyReferenceOperation { Property.Name: "Token", Instance: IObjectCreationOperation source }
                    => _cancellationTokenSourceSymbol is not null && SymbolEqualityComparer.Default.Equals(source.Type, _cancellationTokenSourceSymbol),
                _ => false,
            };
        }
    }
}
