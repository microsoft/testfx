// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;

internal static class RunSettingsUtilities
{
    /// <summary>
    /// Gets the settings to be used while creating XmlReader for runsettings.
    /// </summary>
    /// <remarks>
    /// A new instance is returned on every access so that callers cannot observe changes made by others.
    /// </remarks>
    internal static XmlReaderSettings ReaderSettings => new()
    {
        IgnoreComments = true,
        IgnoreWhitespace = true,
    };

    // The runsettings node names, historically taken from the VSTest object model's Constants type.
    internal const string RunConfigurationSettingsName = "RunConfiguration";

    internal const string TestRunParametersName = "TestRunParameters";

    /// <summary>
    /// Gets the set of user defined test run parameters from settings xml as key value pairs.
    /// </summary>
    /// <param name="settingsXml">The runsettings xml.</param>
    /// <returns>The test run parameters.</returns>
    /// <remarks>If there is no test run parameters section defined in the settingsxml a blank dictionary is returned.</remarks>
    internal static Dictionary<string, object>? GetTestRunParameters(string? settingsXml)
        => GetNodeValue(settingsXml, TestRunParametersName, TestRunParameters.FromXml);

    /// <summary>
    /// Throws if the node has an attribute.
    /// </summary>
    /// <param name="reader"> The reader. </param>
    /// <exception cref="AdapterSettingsException"> Thrown if the node has an attribute. </exception>
    internal static void ThrowOnHasAttributes(XmlReader reader)
    {
        if (reader.HasAttributes)
        {
            reader.MoveToNextAttribute();
            throw new AdapterSettingsException(
                string.Format(
                    CultureInfo.CurrentCulture,
                    Resource.InvalidSettingsXmlAttribute,
                    RunConfigurationSettingsName,
                    reader.Name));
        }
    }

    private static T? GetNodeValue<T>(
        string? settingsXml,
        string nodeName,
        Func<XmlReader, T> nodeParser)
    {
        if (StringEx.IsNullOrWhiteSpace(settingsXml))
        {
            return default;
        }

        // use XmlReader to avoid loading of the plugins in client code (mainly from VS).
        using StringReader stringReader = new(settingsXml);
        var reader = XmlReader.Create(stringReader, ReaderSettings);

        // read to the fist child
        XmlReaderUtilities.ReadToRootNode(reader);
        reader.ReadToNextElement();

        // Read till we reach nodeName element or reach EOF
        while (!string.Equals(reader.Name, nodeName, StringComparison.OrdinalIgnoreCase)
               && !reader.EOF)
        {
            reader.SkipToNextElement();
        }

        if (!reader.EOF)
        {
            // read nodeName element.
            return nodeParser(reader);
        }

        return default;
    }
}
