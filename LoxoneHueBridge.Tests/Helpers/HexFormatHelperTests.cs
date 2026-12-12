using LoxoneHueBridge.Core.Helpers;

namespace LoxoneHueBridge.Tests.Helpers;

public class HexFormatHelperTests
{
    [Theory]
    [InlineData(0x12345678u, "12:34:56:78")]
    [InlineData(0xF0000001u, "F0:00:00:01")]
    [InlineData(0x00000000u, "00:00:00:00")]
    [InlineData(0xFFFFFFFFu, "FF:FF:FF:FF")]
    public void ToHexString_WritesMostSignificantByteFirst(uint value, string expected)
    {
        Assert.Equal(expected, HexFormatHelper.ToHexString(value));
    }

    [Theory]
    [InlineData("12:34:56:78", 0x12345678u)]
    [InlineData("f0:00:00:01", 0xF0000001u)]
    [InlineData("Ab:cD:eF:01", 0xABCDEF01u)]
    public void FromHexString_ParsesUpperAndLowerCase(string text, uint expected)
    {
        Assert.Equal(expected, HexFormatHelper.FromHexString(text));
    }

    [Theory]
    [InlineData(0x13ABCD00u)]
    [InlineData(0xF0000032u)]
    [InlineData(1u)]
    public void RoundTrip_ReturnsOriginalValue(uint value)
    {
        Assert.Equal(value, HexFormatHelper.FromHexString(HexFormatHelper.ToHexString(value)));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("12:34:56")]
    [InlineData("12:34:56:78:9A")]
    [InlineData("12345678")]
    public void FromHexString_RejectsWrongShape(string? text)
    {
        Assert.Throws<ArgumentException>(() => HexFormatHelper.FromHexString(text!));
    }

    [Fact]
    public void FromHexString_RejectsNonHexDigits()
    {
        Assert.Throws<FormatException>(() => HexFormatHelper.FromHexString("12:34:56:ZZ"));
    }

    [Theory]
    [InlineData("12:34:56:78", true)]
    [InlineData("ab:cd:ef:01", true)]
    [InlineData("F0:00:00:01", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("12:34:56", false)]
    [InlineData("1:34:56:78", false)]
    [InlineData("123:34:56:78", false)]
    [InlineData("12:34:56:G8", false)]
    [InlineData("12-34-56-78", false)]
    public void IsValidHexFormat_AcceptsOnlyFourTwoDigitHexBytes(string? text, bool expected)
    {
        Assert.Equal(expected, HexFormatHelper.IsValidHexFormat(text!));
    }
}
