using System.Globalization;
using WhisperShortcut.Core;

namespace WhisperShortcut.Tests;

public class ByteSizeTests
{
    [Theory]
    [InlineData(0L, "0 MB")]
    [InlineData(670_000_000L, "670 MB")]
    [InlineData(999_999_999L, "1000 MB")]
    [InlineData(1_000_000_000L, "1,0 GB")]
    [InlineData(5_700_000_000L, "5,7 GB")]
    public void German_Decimal(long bytes, string expected) => Assert.Equal(expected, ByteSize.German(bytes));

    [Theory]
    [InlineData(512L * 1024 * 1024, "512 MB")]
    [InlineData(1_000_000_000L, "954 MB")]
    [InlineData(16L * 1024 * 1024 * 1024, "16 GB")]
    [InlineData(17_000_000_000L, "16 GB")] // a 16 GB PC reports a little less than 16 GiB
    public void German_BinaryForRam(long bytes, string expected) => Assert.Equal(expected, ByteSize.German(bytes, binary: true));

    [Fact]
    public void German_KeepsTheCommaOnAnEnglishWindows()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("1,2 GB", ByteSize.German(1_200_000_000));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
