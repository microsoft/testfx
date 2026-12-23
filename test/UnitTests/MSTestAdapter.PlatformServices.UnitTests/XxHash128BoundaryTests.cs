// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

using TestFx.Hashing;

namespace System.IO.Hashing.Tests;

public sealed class XxHash128BoundaryTests : TestContainer
{
    public void OneShotAndUnevenStreamingMatchReferenceAtLengthBoundaries()
    {
        const long Seed = -0x1200340056007800;
        // Generated with the reference xxHash library's XXH3_128bits_withSeed entry point.
        (int Length, long Seed, string Expected)[] cases =
        [
            (0, 0, "99AA06D3014798D86001C324468D497F"),
            (1, Seed, "768963149882B89308AEDB761C7740EE"),
            (3, Seed, "8E613DE6A3A8D357969C926ABA3A6BA8"),
            (4, 0, "CD7D824261F3B4251F0F462FD4CF16CF"),
            (8, 0, "998124932F0631F327E4E766B0B56A52"),
            (9, Seed, "2E21711C74B9B72D547A15A8D9CFC874"),
            (16, 0, "9FA02037024A24AC1712E8201562534F"),
            (17, Seed, "69E76F1E0D36D33731F459FA644005C7"),
            (33, Seed, "E6A67D33450D03B16DE2F07C5D560B28"),
            (65, Seed, "A7FC6F13AD9966C6110146915DCC5CF0"),
            (128, 0, "8F4DD4A1EB36CE261E183377FEEF664F"),
            (129, Seed, "D39D060FFAC9C9C7874E022D7C86A73F"),
            (160, 0, "02452B32F3A92A3271949A6BE43327BF"),
            (192, 0, "2A467F187C42862E1336CBFF4A26A7C6"),
            (224, 0, "C129E6E7BEF1840E645E9497A61C524F"),
            (240, 0, "00455F25335265ACC4C417A0DC9E9083"),
            (241, Seed, "7C768D3505620FCA0AA7BA32CDBEB503"),
            (255, Seed, "018D85392C2CDD0BA89BB136112FA6D3"),
            (256, 0, "1B685F54338B8284959878F2D4FDEF20"),
            (257, Seed, "BAF0FFF196938D945C2BC5F132A3CD32"),
            (1024, 0, "5C0497E02DFC09D49A88C54C92975246"),
            (1025, Seed, "2852274D6CDF301E94B18A8E95139305"),
            (2049, Seed, "D920AA42D00614702286686DD85EDC55"),
        ];
        int[] chunkLengths = [1, 63, 193, 7, 511, 65];

        foreach ((int length, long seed, string expected) in cases)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = unchecked((byte)((i * 193) + ((i >> 3) * 17) + 131));
            }

            FormatHash(XxHash128.Hash(data, seed)).Should().Be(expected, "the reference input is {0} bytes with seed {1}", length, seed);

            var hasher = new XxHash128(seed);
            int offset = 0;
            for (int chunk = 0; offset < length; chunk++)
            {
                int count = Math.Min(chunkLengths[chunk % chunkLengths.Length], length - offset);
                hasher.Append(data.AsSpan(offset, count).ToArray());
                offset += count;
            }

            FormatHash(hasher.GetCurrentHash()).Should().Be(expected, "uneven appends must preserve the digest of {0} bytes with seed {1}", length, seed);
        }
    }

    private static string FormatHash(byte[] hash) => BitConverter.ToString(hash).Replace("-", string.Empty);
}
