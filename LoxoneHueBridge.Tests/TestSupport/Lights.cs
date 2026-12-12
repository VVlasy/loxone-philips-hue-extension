using HueApi.Models;

namespace LoxoneHueBridge.Tests.TestSupport;

/// <summary>Builds HueApi light models with the capabilities a test needs.</summary>
public static class Lights
{
    public static Light OnOff(string name) => Build(name);

    public static Light Dimmable(string name) => Build(name, dimming: true);

    public static Light Color(string name) => Build(name, dimming: true, color: true);

    private static Light Build(string name, bool dimming = false, bool color = false)
    {
        var light = new Light
        {
            Id = Guid.NewGuid(),
            Metadata = new() { Name = name },
        };
        if (dimming) light.Dimming = new() { Brightness = 100 };
        if (color) light.Color = new();
        return light;
    }
}
