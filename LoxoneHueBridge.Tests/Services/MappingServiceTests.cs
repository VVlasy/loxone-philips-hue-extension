using LoxoneHueBridge.Core.Helpers;
using LoxoneHueBridge.Core.Models;
using LoxoneHueBridge.Core.Services;
using LoxoneHueBridge.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;

namespace LoxoneHueBridge.Tests.Services;

public class MappingServiceTests : IDisposable
{
    private readonly MappingService _service = new(NullLogger<MappingService>.Instance);
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static HueMapping Mapping(string ext, string dev, string type = "digital", Guid? hueId = null) =>
        new(ext, dev, hueId ?? Guid.NewGuid(), "light", type);

    [Fact]
    public void AddThenGet_ReturnsMappingByExtensionAndDevice()
    {
        var mapping = Mapping("13:00:00:01", "F0:00:00:01");
        _service.AddMapping(mapping);

        Assert.Same(mapping, _service.GetMapping("13:00:00:01", "F0:00:00:01"));
        Assert.Null(_service.GetMapping("13:00:00:01", "F0:00:00:02"));
        Assert.Null(_service.GetMapping("13:00:00:02", "F0:00:00:01"));
    }

    [Fact]
    public void AddWithSameKey_ReplacesExistingMapping()
    {
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01", "digital"));
        var replacement = Mapping("13:00:00:01", "F0:00:00:01", "rgbw");
        _service.AddMapping(replacement);

        var all = _service.GetAllMappings().ToList();
        Assert.Single(all);
        Assert.Same(replacement, all[0]);
    }

    [Fact]
    public async Task Remove_DeletesOnlyThatMapping()
    {
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01"));
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:02"));

        await _service.RemoveMappingAsync("13:00:00:01", "F0:00:00:01");

        var remaining = await _service.GetAllMappingsAsync();
        Assert.Single(remaining);
        Assert.Equal("F0:00:00:02", remaining[0].DeviceSerial);
    }

    [Fact]
    public void Remove_UnknownKey_DoesNothing()
    {
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01"));
        _service.RemoveMapping("13:00:00:09", "F0:00:00:09");
        Assert.Single(_service.GetAllMappings());
    }

    [Fact]
    public void GetAllMappings_ReturnsSnapshot()
    {
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01"));
        var snapshot = _service.GetAllMappings();

        _service.ClearMappings();

        Assert.Single(snapshot);
        Assert.Empty(_service.GetAllMappings());
    }

    [Fact]
    public async Task SaveThenLoad_RoundTripsMappings()
    {
        var hueId = Guid.NewGuid();
        _service.AddMapping(new HueMapping("13:00:00:01", "F0:00:00:01", hueId, "light", "rgbw",
            new Dictionary<string, object> { ["LightName"] = "Kitchen" }));
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:02", "analog"));
        var path = _temp.File("mappings.json");

        await _service.SaveMappingsAsync(path);

        var reloaded = new MappingService(NullLogger<MappingService>.Instance);
        await reloaded.LoadMappingsAsync(path);

        var loaded = reloaded.GetMapping("13:00:00:01", "F0:00:00:01");
        Assert.NotNull(loaded);
        Assert.Equal(hueId, loaded!.HueTargetId);
        Assert.Equal("light", loaded.HueTargetType);
        Assert.Equal("rgbw", loaded.MappingType);
        Assert.Equal("Kitchen", loaded.Options!["LightName"].ToString());
        Assert.Equal("analog", reloaded.GetMapping("13:00:00:01", "F0:00:00:02")!.MappingType);
    }

    [Fact]
    public async Task Save_CreatesMissingDirectory()
    {
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01"));
        var path = _temp.File("nested", "dir", "mappings.json");

        await _service.SaveMappingsAsync(path);

        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Load_MissingFile_KeepsEmptyState()
    {
        await _service.LoadMappingsAsync(_temp.File("does-not-exist.json"));
        Assert.Empty(_service.GetAllMappings());
    }

    [Fact]
    public async Task Load_ReplacesInMemoryMappings()
    {
        var path = _temp.File("mappings.json");
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01"));
        await _service.SaveMappingsAsync(path);

        _service.ClearMappings();
        _service.AddMapping(Mapping("13:00:00:99", "F0:00:00:99"));
        await _service.LoadMappingsAsync(path);

        var all = _service.GetAllMappings().ToList();
        Assert.Single(all);
        Assert.Equal("13:00:00:01", all[0].ExtensionSerial);
    }

    [Fact]
    public async Task Load_CorruptFile_DoesNotThrowAndKeepsExistingMappings()
    {
        var path = _temp.File("mappings.json");
        await File.WriteAllTextAsync(path, "{ not json");
        _service.AddMapping(Mapping("13:00:00:01", "F0:00:00:01"));

        await _service.LoadMappingsAsync(path);

        Assert.Single(_service.GetAllMappings());
    }

    [Fact]
    public async Task Load_ShippedMappingsFile_Parses()
    {
        // The Web project ships a mappings.json; it must stay loadable.
        var shipped = Path.Combine(RepoRoot(), "LoxoneHueBridge.Web", "mappings.json");
        Assert.True(File.Exists(shipped), $"Missing {shipped}");

        await _service.LoadMappingsAsync(shipped);

        var all = _service.GetAllMappings().ToList();
        Assert.NotEmpty(all);
        Assert.All(all, m =>
        {
            Assert.True(HexFormatHelper.IsValidHexFormat(m.ExtensionSerial), m.ExtensionSerial);
            Assert.True(HexFormatHelper.IsValidHexFormat(m.DeviceSerial), m.DeviceSerial);
            Assert.NotEqual(Guid.Empty, m.HueTargetId);
            Assert.Contains(m.MappingType, new[] { "digital", "analog", "rgbw" });
        });
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LoxoneHueBridge.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found");
    }
}
