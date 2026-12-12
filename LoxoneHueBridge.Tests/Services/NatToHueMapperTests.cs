using HueApi.Models;
using LoxoneHueBridge.Core.Models;
using LoxoneHueBridge.Core.Services;
using LoxoneHueBridge.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace LoxoneHueBridge.Tests.Services;

public class NatToHueMapperTests
{
    private readonly IHueService _hue = Substitute.For<IHueService>();
    private readonly NatToHueMapper _mapper;
    private readonly Light[] _lights = { Lights.Color("A"), Lights.Color("B"), Lights.Color("C") };

    public NatToHueMapperTests()
    {
        _hue.GetLightsAsync(Arg.Any<CancellationToken>()).Returns(_lights);
        _mapper = new NatToHueMapper(
            NullLogger<NatToHueMapper>.Instance,
            Substitute.For<IMappingService>(),
            _hue);
    }

    [Fact]
    public async Task NoLights_SendsNothing()
    {
        _hue.GetLightsAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<Light>());

        await _mapper.ProcessNatEventAsync(new DigitalChangedEvent(1, DateTime.UtcNow, true));

        await _hue.DidNotReceiveWithAnyArgs().SetLightStateAsync(default(Guid), default);
        await _hue.DidNotReceiveWithAnyArgs().SetLightColorAsync(default(Guid), default, default, default);
    }

    [Theory]
    [InlineData(0u, 0)]
    [InlineData(1u, 1)]
    [InlineData(4u, 1)]
    [InlineData(5u, 2)]
    public async Task Digital_TargetsLightByDeviceIdModuloCount(uint deviceId, int expectedIndex)
    {
        await _mapper.ProcessNatEventAsync(new DigitalChangedEvent(deviceId, DateTime.UtcNow, true));

        await _hue.Received(1).SetLightStateAsync(_lights[expectedIndex].Id, true, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Digital_Off_TurnsLightOff()
    {
        await _mapper.ProcessNatEventAsync(new DigitalChangedEvent(0, DateTime.UtcNow, false));

        await _hue.Received(1).SetLightStateAsync(_lights[0].Id, false, null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0.0, false, (byte)0)]
    [InlineData(50.0, true, (byte)127)]
    [InlineData(100.0, true, (byte)254)]
    [InlineData(250.0, true, (byte)254)] // clamped to Hue maximum
    [InlineData(-10.0, false, (byte)0)]  // clamped to zero
    public async Task Analog_ScalesPercentToHueBrightness(double percent, bool expectedOn, byte expectedBrightness)
    {
        await _mapper.ProcessNatEventAsync(new AnalogChangedEvent(0, DateTime.UtcNow, percent));

        await _hue.Received(1).SetLightStateAsync(_lights[0].Id, expectedOn, expectedBrightness, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rgbw_SendsRgbToLight()
    {
        await _mapper.ProcessNatEventAsync(new RgbwChangedEvent(2, DateTime.UtcNow, 255, 128, 1, 99));

        await _hue.Received(1).SetLightColorAsync(_lights[2].Id, 255, 128, 1, null, Arg.Any<CancellationToken>());
    }
}
