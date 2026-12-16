// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MSTest.Windows.UIAutomation.UnitTests;

internal sealed class StubTestContext : TestContext
{
    public StubTestContext(CancellationTokenSource cancellationTokenSource)
        => CancellationTokenSource = cancellationTokenSource;

    public override IDictionary<string, object?> Properties { get; } = new Dictionary<string, object?>();

    public override void AddResultFile(string fileName) => throw new NotSupportedException();

    public override void DisplayMessage(MessageLevel messageLevel, string message) => throw new NotSupportedException();

    public override void Write(string? message) => throw new NotSupportedException();

    public override void Write(string format, params object?[] args) => throw new NotSupportedException();

    public override void WriteLine(string? message) => throw new NotSupportedException();

    public override void WriteLine(string format, params object?[] args) => throw new NotSupportedException();
}
