// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace MSTest.Analyzers;

public sealed partial class TestWithTimeoutShouldObserveCancellationTokenAnalyzer
{
    private sealed partial class ObservationAnalysis
    {
        public void ComputePossibleRefOrOutTokenReads(ImmutableArray<IOperation> operations, CancellationToken cancellationToken)
        {
            var writtenLocals = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
            var earliestWrites = new Dictionary<ILocalSymbol, int>(SymbolEqualityComparer.Default);
            foreach (IArgumentOperation argument in operations.OfType<IArgumentOperation>())
            {
                if (GetRefOrOutLocal(argument) is { } local && IsTokenType(local.Type))
                {
                    writtenLocals.Add(local);
                    int writeEnd = argument.Parent is IInvocationOperation or IObjectCreationOperation
                        ? argument.Parent.Syntax.Span.End
                        : 0;
                    if (!earliestWrites.TryGetValue(local, out int previous) || writeEnd < previous)
                    {
                        earliestWrites[local] = writeEnd;
                    }
                }
            }

            if (writtenLocals.Count == 0)
            {
                return;
            }

            if (operations.OfType<ILocalReferenceOperation>().Any(reference =>
                writtenLocals.Contains(reference.Local) && HasUncertainLocalFlow(reference)))
            {
                MarkPossibleReads();
                return;
            }

            if (operations.Any(operation => operation is ITryOperation))
            {
                // Loops, gotos and exception filters can execute a later write before an earlier read.
                bool preservesReadOrder = !operations.Any(operation =>
                    operation is ILoopOperation or IBranchOperation { BranchKind: BranchKind.GoTo }
                    || (operation is ITryOperation tryOperation && tryOperation.Catches.Any(catchOperation => catchOperation.Filter is not null)));
                MarkPossibleReads(requirePriorWrite: preservesReadOrder);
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
                MarkPossibleReads();
                return;
            }

            var incoming = new HashSet<ILocalSymbol>?[graph.Blocks.Length];
            var pending = new Queue<BasicBlock>();
            incoming[0] = [with(SymbolEqualityComparer.Default)];
            pending.Enqueue(graph.Blocks[0]);
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                BasicBlock block = pending.Dequeue();
                var possibleTokens = new HashSet<ILocalSymbol>(incoming[block.Ordinal]!, SymbolEqualityComparer.Default);
                foreach (IOperation operation in block.Operations)
                {
                    TrackRefOrOutLocalReads(operation, possibleTokens);
                }

                if (block.BranchValue is { } branchValue)
                {
                    TrackRefOrOutLocalReads(branchValue, possibleTokens);
                }

                Propagate(block.FallThroughSuccessor?.Destination, possibleTokens);
                Propagate(block.ConditionalSuccessor?.Destination, possibleTokens);
            }

            void MarkPossibleReads(bool requirePriorWrite = false)
            {
                foreach (ILocalReferenceOperation reference in operations.OfType<ILocalReferenceOperation>())
                {
                    if (writtenLocals.Contains(reference.Local)
                        && (!requirePriorWrite || earliestWrites[reference.Local] <= reference.Syntax.SpanStart)
                        && !IsInsideNameOf(reference)
                        && !IsWriteOnlyReference(reference))
                    {
                        _possibleRefOrOutTokenReads.Add(reference.Syntax.Span);
                    }
                }
            }

            void Propagate(BasicBlock? destination, HashSet<ILocalSymbol> possibleTokens)
            {
                if (destination is null || !destination.IsReachable)
                {
                    return;
                }

                if (incoming[destination.Ordinal] is not { } previous)
                {
                    incoming[destination.Ordinal] = new HashSet<ILocalSymbol>(possibleTokens, SymbolEqualityComparer.Default);
                    pending.Enqueue(destination);
                    return;
                }

                int previousCount = previous.Count;
                previous.UnionWith(possibleTokens);
                if (previous.Count != previousCount)
                {
                    pending.Enqueue(destination);
                }
            }
        }

        private bool TrackRefOrOutLocalReads(IOperation operation, HashSet<ILocalSymbol> possibleTokens)
        {
            if (operation is ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } assignment
                && IsTokenType(target.Type))
            {
                bool mayCarry = TrackRefOrOutLocalReads(assignment.Value, possibleTokens);
                if (mayCarry)
                {
                    possibleTokens.Add(target.Local);
                }
                else
                {
                    possibleTokens.Remove(target.Local);
                }

                return mayCarry;
            }

            if (operation is ILocalReferenceOperation reference)
            {
                bool mayCarry = possibleTokens.Contains(reference.Local)
                    && !IsInsideNameOf(reference)
                    && !IsWriteOnlyReference(reference);
                if (mayCarry)
                {
                    _possibleRefOrOutTokenReads.Add(reference.Syntax.Span);
                }

                return mayCarry;
            }

            bool carriesToken = false;
            foreach (IOperation child in operation.ChildOperations)
            {
                carriesToken |= TrackRefOrOutLocalReads(child, possibleTokens);
            }

            ImmutableArray<IArgumentOperation> arguments = operation switch
            {
                IInvocationOperation invocation => invocation.Arguments,
                IObjectCreationOperation creation => creation.Arguments,
                _ => [],
            };
            foreach (IArgumentOperation argument in arguments)
            {
                if (GetRefOrOutLocal(argument) is { } local && IsTokenType(local.Type))
                {
                    possibleTokens.Add(local);
                }
            }

            return carriesToken;
        }

        private static ILocalSymbol? GetRefOrOutLocal(IArgumentOperation argument)
        {
            if (argument.Parameter?.RefKind is not (RefKind.Ref or RefKind.Out))
            {
                return null;
            }

            IOperation value = argument.Value;
            while (value is IConversionOperation or IParenthesizedOperation or IDeclarationExpressionOperation)
            {
                value = value switch
                {
                    IConversionOperation conversion => conversion.Operand,
                    IParenthesizedOperation parenthesized => parenthesized.Operand,
                    IDeclarationExpressionOperation declaration => declaration.Expression,
                    _ => value,
                };
            }

            return (value as ILocalReferenceOperation)?.Local;
        }

        private static bool HasUncertainLocalFlow(ILocalReferenceOperation reference)
        {
            IOperation child = reference;
            for (IOperation? parent = reference.Parent; parent is not null; child = parent, parent = parent.Parent)
            {
                if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation
                    or IVariableDeclaratorOperation { Symbol.RefKind: not RefKind.None }
                    || (parent is IDeconstructionAssignmentOperation deconstruction && ReferenceEquals(deconstruction.Target, child)))
                {
                    return true;
                }
            }

            return reference.Local.RefKind is not RefKind.None;
        }
    }
}
