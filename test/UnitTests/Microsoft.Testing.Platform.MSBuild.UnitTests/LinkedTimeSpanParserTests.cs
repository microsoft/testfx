// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class LinkedTimeSpanParserTests
{
    [TestMethod]
    public void TryCreateTimeSpan_WhenFactoryThrowsArgumentException_ReturnsFalseAndClearsResult()
    {
        Func<double, TimeSpan> factory = static _ => throw new ArgumentException("Invalid interval.");

        foreach (Type parser in LinkedPlatformHelpersTests.GetLinkedTypes("Helpers.TimeSpanParser"))
        {
            MethodInfo tryCreate = parser.GetMethod("TryCreateTimeSpan", BindingFlags.Static | BindingFlags.NonPublic)!;
            object?[] arguments = [factory, 1d, TimeSpan.FromDays(1)];

            Assert.IsFalse((bool)tryCreate.Invoke(null, arguments)!, parser.Assembly.GetName().Name);
            Assert.AreEqual(TimeSpan.Zero, (TimeSpan)arguments[2]!);
        }
    }
}
