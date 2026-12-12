using System.Text.Json;
using LoxoneHueBridge.Core.Services;
using LoxoneHueBridge.Tests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace LoxoneHueBridge.Tests.Services;

// ConfigurationWriter resolves appsettings*.json against the current directory,
// so these tests change it and must not run in parallel with each other.
[CollectionDefinition(nameof(CurrentDirectoryCollection), DisableParallelization = true)]
public class CurrentDirectoryCollection { }

[Collection(nameof(CurrentDirectoryCollection))]
public class ConfigurationWriterTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private ConfigurationWriter CreateWriter(string environmentName)
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns(environmentName);

        var previous = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_temp.Path);
        try
        {
            return new ConfigurationWriter(Substitute.For<IConfiguration>(), env);
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
        }
    }

    private JsonElement ReadJson(string fileName) =>
        JsonDocument.Parse(File.ReadAllText(_temp.File(fileName))).RootElement;

    [Fact]
    public async Task Update_SetsNestedKeyAndKeepsUnrelatedSettings()
    {
        File.WriteAllText(_temp.File("appsettings.json"), """
            {
              "Logging": { "LogLevel": { "Default": "Information" } },
              "LoxoneHueBridge": { "CanInterface": "can0", "HueBridge": { "AutoDiscover": true } }
            }
            """);
        var writer = CreateWriter("Production");

        await writer.UpdateConfigurationAsync("LoxoneHueBridge:HueBridge:AppKey", "secret-key");

        var root = ReadJson("appsettings.json");
        var bridge = root.GetProperty("LoxoneHueBridge").GetProperty("HueBridge");
        Assert.Equal("secret-key", bridge.GetProperty("AppKey").GetString());
        Assert.True(bridge.GetProperty("AutoDiscover").GetBoolean());
        Assert.Equal("can0", root.GetProperty("LoxoneHueBridge").GetProperty("CanInterface").GetString());
        Assert.Equal("Information", root.GetProperty("Logging").GetProperty("LogLevel").GetProperty("Default").GetString());
    }

    [Fact]
    public async Task Update_NullValueRemovesKey()
    {
        File.WriteAllText(_temp.File("appsettings.json"), """
            { "LoxoneHueBridge": { "HueBridge": { "AppKey": "old", "ManualIpAddress": "10.0.0.2" } } }
            """);
        var writer = CreateWriter("Production");

        await writer.UpdateConfigurationAsync(new Dictionary<string, object?>
        {
            ["LoxoneHueBridge:HueBridge:AppKey"] = null,
            ["LoxoneHueBridge:HueBridge:ManualIpAddress"] = "10.0.0.3",
        });

        var bridge = ReadJson("appsettings.json").GetProperty("LoxoneHueBridge").GetProperty("HueBridge");
        Assert.False(bridge.TryGetProperty("AppKey", out _));
        Assert.Equal("10.0.0.3", bridge.GetProperty("ManualIpAddress").GetString());
    }

    [Fact]
    public async Task Update_CreatesFileAndIntermediateSectionsWhenMissing()
    {
        var writer = CreateWriter("Production");

        await writer.UpdateConfigurationAsync("A:B:C", 42);

        Assert.Equal(42, ReadJson("appsettings.json").GetProperty("A").GetProperty("B").GetProperty("C").GetInt32());
    }

    [Fact]
    public async Task Update_ReplacesScalarThatSitsWhereASectionIsNeeded()
    {
        File.WriteAllText(_temp.File("appsettings.json"), """{ "A": "scalar" }""");
        var writer = CreateWriter("Production");

        await writer.UpdateConfigurationAsync("A:B", true);

        Assert.True(ReadJson("appsettings.json").GetProperty("A").GetProperty("B").GetBoolean());
    }

    [Fact]
    public async Task Update_InDevelopmentWithEnvironmentFile_WritesEnvironmentFileOnly()
    {
        const string baseJson = """{ "LoxoneHueBridge": { "MockMode": false } }""";
        File.WriteAllText(_temp.File("appsettings.json"), baseJson);
        File.WriteAllText(_temp.File("appsettings.Development.json"), """{ "LoxoneHueBridge": { "MockMode": true } }""");
        var writer = CreateWriter(Environments.Development);

        await writer.UpdateConfigurationAsync("LoxoneHueBridge:HueBridge:AppKey", "dev-key");

        Assert.Equal(baseJson, File.ReadAllText(_temp.File("appsettings.json")));
        var dev = ReadJson("appsettings.Development.json").GetProperty("LoxoneHueBridge");
        Assert.True(dev.GetProperty("MockMode").GetBoolean());
        Assert.Equal("dev-key", dev.GetProperty("HueBridge").GetProperty("AppKey").GetString());
    }

    [Fact]
    public async Task Update_InDevelopmentWithoutEnvironmentFile_WritesBaseFile()
    {
        File.WriteAllText(_temp.File("appsettings.json"), "{}");
        var writer = CreateWriter(Environments.Development);

        await writer.UpdateConfigurationAsync("X", "y");

        Assert.Equal("y", ReadJson("appsettings.json").GetProperty("X").GetString());
        Assert.False(File.Exists(_temp.File("appsettings.Development.json")));
    }

    [Fact]
    public async Task Update_InvalidJson_StartsFromEmptyConfiguration()
    {
        File.WriteAllText(_temp.File("appsettings.json"), "{ broken");
        var writer = CreateWriter("Production");

        await writer.UpdateConfigurationAsync("X", "y");

        Assert.Equal("y", ReadJson("appsettings.json").GetProperty("X").GetString());
    }
}
