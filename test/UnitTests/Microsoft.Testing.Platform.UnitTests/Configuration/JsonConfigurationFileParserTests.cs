// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;

using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Resources;

namespace Microsoft.Testing.Platform.UnitTests;

[TestClass]
public sealed class JsonConfigurationFileParserTests
{
    [TestMethod]
    [DataRow("{\"a\":\"1\",\"a\":\"2\"}", "a")]
    [DataRow("{\"outer\":{\"name\":\"1\",\"name\":\"2\"}}", "outer:name")]
    [DataRow("{\"outer\":[{\"name\":\"1\",\"name\":\"2\"}]}", "outer:0:name")]
    public void Parse_DuplicateProperty_ThrowsFormatExceptionWithFlattenedPath(string json, string expectedKey)
    {
        FormatException exception = Assert.ThrowsExactly<FormatException>(() => Parse(json));

        Assert.AreEqual(
            string.Format(CultureInfo.InvariantCulture, PlatformResources.GetResourceString("JsonConfigurationFileParserDuplicateKeyErrorMessage"), expectedKey),
            exception.Message);
    }

    [TestMethod]
    [DataRow("{\"a\":1} trailing")]
    [DataRow("{\"a\":1}\0 trailing")]
    [DataRow("{\"a\":1}\0")]
    public void Parse_ContentAfterRootObject_ThrowsJsonReaderException(string json)
    {
        // Each parser throws its own reader exception type (Jsonite.JsonException on the Jsonite based
        // path, System.Text.Json.JsonReaderException on the System.Text.Json based path), so the
        // assertion matches on the type name rather than on the type itself.
        Exception exception = Assert.Throws<Exception>(() => Parse(json));

        Assert.IsTrue(
            exception.GetType().Name is "JsonException" or "JsonReaderException",
            $"Unexpected exception type '{exception.GetType().FullName}'.");
    }

    [TestMethod]
    public void Parse_WhitespaceAfterRootObject_IsAccepted()
    {
        Dictionary<string, string?> singleValueData = Parse("{\"a\":1} \r\n\t").SingleValueData;

        Assert.AreEqual("1", singleValueData["a"]);
    }

    private static (Dictionary<string, string?> SingleValueData, Dictionary<string, string?> PropertyToAllChildren) Parse(string json) =>
        JsonConfigurationFileParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)));
}
