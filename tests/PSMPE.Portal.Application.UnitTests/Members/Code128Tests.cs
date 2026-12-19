using PSMPE.Portal.Application.Members;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

public class Code128Tests
{
    [Fact]
    public void Encode_A_is_start_B_then_A_then_checksum_then_stop()
    {
        // Start B = 104, 'A' = 33, checksum = (104 + 1*33) mod 103 = 34 -> pattern 131123.
        Assert.Equal("211214" + "111323" + "131123" + "2331112", Code128.Encode("A"));
    }

    [Fact]
    public void Every_symbol_pattern_is_11_modules_wide_and_the_stop_is_13()
    {
        Assert.Equal(107, Code128.Patterns.Count);
        for (var i = 0; i < 106; i++)
        {
            Assert.Equal(11, Code128.Patterns[i].Sum(c => c - '0'));
        }

        Assert.Equal(13, Code128.Patterns[106].Sum(c => c - '0'));
    }

    [Fact]
    public void Encoded_width_is_11_modules_per_symbol_plus_2_for_the_stop()
    {
        var bars = Code128.Encode("PE0012"); // start + 6 chars + checksum = 8 symbols + stop

        Assert.Equal(8 * 11 + 13, bars.Sum(c => c - '0'));
    }

    [Theory]
    [InlineData("")]
    [InlineData("PÉ0012")]
    [InlineData("tab\there")]
    public void Encode_rejects_empty_and_unprintable_input(string value)
    {
        Assert.Throws<ArgumentException>(() => Code128.Encode(value));
    }
}
