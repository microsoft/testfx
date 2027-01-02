// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Services;

namespace Microsoft.Testing.Platform.UnitTests.Services;

[TestClass]
public sealed class PlatformInformationTests
{
    [TestMethod]
    public void BuildDate_MatchesAssemblyMetadataAtMidnightUtc()
    {
        string? expectedDate = typeof(IPlatformInformation).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "Microsoft.Testing.Platform.Application.BuildTimeUTC").Value;

        DateTimeOffset? buildDate = new PlatformInformation().BuildDate;

        Assert.IsNotNull(buildDate);
        DateTimeOffset actualDate = buildDate.Value;
        Assert.AreEqual(expectedDate, actualDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
        Assert.AreEqual(TimeSpan.Zero, actualDate.Offset);
        Assert.AreEqual(TimeSpan.Zero, actualDate.TimeOfDay);

        // The build machine's culture must not leak into the metadata: a culture with a non-Gregorian calendar
        // writes a year such as 2570 (th-TH) or 1448 (ar-SA) that still matches the yyyy/MM/dd shape.
        Assert.IsGreaterThanOrEqualTo(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), actualDate);
        Assert.IsLessThanOrEqualTo(DateTimeOffset.UtcNow.AddDays(1), actualDate);
    }

    [TestMethod]
    public void PlatformIdentity_AdvertisesTheOwningAssemblyVersionAndCommit()
    {
        string manifestVersion = typeof(IPlatformInformation).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        string[] components = manifestVersion.Split('+');
        Assert.IsTrue(components.Length is 1 or 2);
        PlatformInformation platform = new();

        Assert.AreEqual("Microsoft.Testing.Platform", platform.Name);
        Assert.AreEqual(components[0], platform.Version);
        Assert.AreEqual(components.Length == 2 ? components[1] : null, platform.CommitHash);
        Assert.AreEqual(PlatformVersion.Version, components[0]);
    }
}
