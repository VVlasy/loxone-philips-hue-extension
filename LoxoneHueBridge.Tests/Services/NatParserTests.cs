using LoxoneHueBridge.Core.Models;
using LoxoneHueBridge.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace LoxoneHueBridge.Tests.Services;

public class NatParserTests
{
    private readonly NatParser _parser = new(NullLogger<NatParser>.Instance);

    private static NatFrame Frame(NatCommandType type, byte deviceId, params byte[] data) =>
        new(CanId: 0x10000000, CommandType: type, DeviceId: deviceId, Data: data);

    [Theory]
    [InlineData(NatCommandType.DigitalOutput, (byte)1, true)]
    [InlineData(NatCommandType.DigitalInput, (byte)0xFF, true)]
    [InlineData(NatCommandType.DigitalOutput, (byte)0, false)]
    public void Digital_FirstByteNonZeroMeansOn(NatCommandType type, byte firstByte, bool expected)
    {
        var result = _parser.ParseFrame(Frame(type, 7, firstByte));

        var digital = Assert.IsType<DigitalChangedEvent>(result);
        Assert.Equal(7u, digital.DeviceId);
        Assert.Equal(expected, digital.Value);
    }

    [Fact]
    public void Digital_WithoutData_ReturnsNull()
    {
        Assert.Null(_parser.ParseFrame(Frame(NatCommandType.DigitalOutput, 1)));
    }

    [Theory]
    [InlineData(NatCommandType.AnalogOutput)]
    [InlineData(NatCommandType.AnalogInput)]
    public void Analog_ReadsLittleEndianMicrounits(NatCommandType type)
    {
        // 1_500_000 = 0x0016E360, little-endian on the wire
        var result = _parser.ParseFrame(Frame(type, 3, 0x60, 0xE3, 0x16, 0x00));

        var analog = Assert.IsType<AnalogChangedEvent>(result);
        Assert.Equal(3u, analog.DeviceId);
        Assert.Equal(1.5, analog.Value, precision: 9);
    }

    [Fact]
    public void Analog_WithFewerThanFourBytes_ReturnsNull()
    {
        Assert.Null(_parser.ParseFrame(Frame(NatCommandType.AnalogOutput, 1, 0x01, 0x02, 0x03)));
    }

    [Theory]
    [InlineData(NatCommandType.RgbwOutput)]
    [InlineData(NatCommandType.RgbwInput)]
    public void Rgbw_MapsBytesToChannels(NatCommandType type)
    {
        var result = _parser.ParseFrame(Frame(type, 9, 10, 20, 30, 40));

        var rgbw = Assert.IsType<RgbwChangedEvent>(result);
        Assert.Equal((byte)10, rgbw.Red);
        Assert.Equal((byte)20, rgbw.Green);
        Assert.Equal((byte)30, rgbw.Blue);
        Assert.Equal((byte)40, rgbw.White);
    }

    [Fact]
    public void Rgbw_WithFewerThanFourBytes_ReturnsNull()
    {
        Assert.Null(_parser.ParseFrame(Frame(NatCommandType.RgbwOutput, 1, 1, 2, 3)));
    }

    [Fact]
    public void UnknownCommandType_ReturnsNull()
    {
        Assert.Null(_parser.ParseFrame(Frame((NatCommandType)0x42, 1, 1, 2, 3, 4)));
    }

    [Fact]
    public void Timestamp_IsUtcNow()
    {
        var before = DateTime.UtcNow;
        var result = _parser.ParseFrame(Frame(NatCommandType.DigitalOutput, 1, 1));
        var after = DateTime.UtcNow;

        Assert.NotNull(result);
        Assert.InRange(result!.Timestamp, before, after);
    }
}
