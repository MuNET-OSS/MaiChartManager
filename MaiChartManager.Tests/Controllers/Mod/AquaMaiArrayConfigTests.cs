using System.Reflection;
using System.Text.Json;
using AquaMai.Config.Dto;
using AquaMai.Config.HeadlessLoader;
using AquaMai.Config.Interfaces;

namespace MaiChartManager.Tests.Controllers.Mod;

public class AquaMaiArrayConfigTests
{
    private const string AquaMaiV2DllPath = "/home/clansty/Projects/MuNET/AquaMai-key-command/Output/AquaMai.dll";
    private const string AquaMaiV1DllPath = "/home/clansty/Projects/MuNET/AquaMai/Output/AquaMai.dll";

    [Theory]
    [InlineData("1.1", true)]
    [InlineData("1.2", true)]
    [InlineData("2.0", true)]
    [InlineData("2.5", true)]
    [InlineData("1.0", false)]
    [InlineData("0.9", false)]
    [InlineData("3.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("invalid", false)]
    public void IsSupportedApiVersion_ChecksMajorAndMinor(string? version, bool expected)
    {
        Assert.Equal(expected, AquaMaiConfigDto.IsSupportedApiVersion(version));
    }

    [Fact]
    public void V2_KeyCommand_DtoAndRoundTrip()
    {
        Assert.True(File.Exists(AquaMaiV2DllPath), $"Missing built AquaMai 2.0 DLL at {AquaMaiV2DllPath}");

        var configInterface = HeadlessConfigLoader.LoadFromPacked(AquaMaiV2DllPath);
        Assert.Equal("2.0", configInterface.ApiVersion);
        Assert.True(AquaMaiConfigDto.IsSupportedApiVersion(configInterface.ApiVersion));

        var config = configInterface.CreateConfig();
        var dto = AquaMaiConfigDto.From(config, null);

        var section = Assert.Single(dto.Sections, s => s.Path == "Fancy.KeyCommand");
        Assert.Contains(section.Entries, e => e.Name == "DebounceMs");
        var commandsEntry = Assert.Single(section.Entries, e => e.Name == "Commands");
        Assert.NotNull(commandsEntry.ArrayElement);
        Assert.NotNull(commandsEntry.ArrayElement!.Fields);
        Assert.Equal(
            ["Key", "LongPress", "HideWindow", "Command"],
            commandsEntry.ArrayElement.Fields!.Select(f => f.Name).ToArray());

        // 空数组默认值比较必须为 true，避免未修改时被误标为已改
        var commandsRef = config.ReflectionManager.GetEntry("Fancy.KeyCommand.Commands");
        var initialState = config.GetEntryState(commandsRef);
        Assert.True(AquaMaiConfigDto.AreValuesEqual(initialState.Value, initialState.DefaultValue));

        // 模拟前端通过 JSON 提交修改（含两条命令，顺序调整）
        var json = """
        [
          { "key": "CustomFn2", "longPress": true, "hideWindow": false, "command": "switch_chuni.bat" },
          { "key": "F12", "longPress": false, "hideWindow": true, "command": "echo \"hello\"" }
        ]
        """;
        using var jsonDoc = JsonDocument.Parse(json);
        var deserialized = AquaMaiConfigDto.DeserializeValue(jsonDoc.RootElement, commandsRef.Field.FieldType);
        Assert.NotNull(deserialized);
        Assert.False(AquaMaiConfigDto.AreValuesEqual(initialState.Value, deserialized));

        var debounceRef = config.ReflectionManager.GetEntry("Fancy.KeyCommand.DebounceMs");
        config.SetSectionEnabled(config.ReflectionManager.GetSection("Fancy.KeyCommand"), true);
        config.SetEntryValue(debounceRef, 500);
        config.SetEntryValue(commandsRef, deserialized!);

        var serializer = configInterface.CreateConfigSerializer(new IConfigSerializer.Options
        {
            Lang = "zh",
            IncludeBanner = false
        });
        var toml = serializer.Serialize(config);

        var idxDebounce = toml.IndexOf("DebounceMs = 500", StringComparison.Ordinal);
        var idxArray = toml.IndexOf("[[Fancy.KeyCommand.Commands]]", StringComparison.Ordinal);
        Assert.True(idxDebounce >= 0 && idxArray > idxDebounce, "DebounceMs must appear before [[Fancy.KeyCommand.Commands]]");

        // 再次解析序列化后的 TOML，确认全部字段往返一致
        var config2 = configInterface.CreateConfig();
        var view2 = configInterface.CreateConfigView(toml);
        configInterface.GetConfigParser().Parse(config2, view2);

        Assert.True(config2.GetSectionState(config2.ReflectionManager.GetSection("Fancy.KeyCommand")).Enabled);
        Assert.Equal(500, config2.GetEntryState(config2.ReflectionManager.GetEntry("Fancy.KeyCommand.DebounceMs")).Value);
        var roundTripped = config2.GetEntryState(config2.ReflectionManager.GetEntry("Fancy.KeyCommand.Commands")).Value;
        Assert.True(AquaMaiConfigDto.AreValuesEqual(deserialized, roundTripped));

        // 验证省略可选字段时保留默认值，且仅写 [Fancy.KeyCommand] + [[Fancy.KeyCommand.Commands]] 即可正常解析
        var partialItemToml = """
        Version = "2.6"

        [Fancy.KeyCommand]
        [[Fancy.KeyCommand.Commands]]
        Key = "CustomFn1"
        Command = "test.bat"
        """;
        var config3 = configInterface.CreateConfig();
        var view3 = configInterface.CreateConfigView(partialItemToml);
        configInterface.GetConfigParser().Parse(config3, view3);

        Assert.True(config3.GetSectionState(config3.ReflectionManager.GetSection("Fancy.KeyCommand")).Enabled);
        var items3 = (Array)config3.GetEntryState(config3.ReflectionManager.GetEntry("Fancy.KeyCommand.Commands")).Value;
        Assert.Single(items3);
        var item3 = items3.GetValue(0)!;
        Assert.Equal("CustomFn1", item3.GetType().GetField("key")!.GetValue(item3)!.ToString());
        Assert.Equal(false, item3.GetType().GetField("longPress")!.GetValue(item3));
        Assert.Equal(true, item3.GetType().GetField("hideWindow")!.GetValue(item3));
        Assert.Equal("test.bat", item3.GetType().GetField("command")!.GetValue(item3));

        // Tomlet 5.4.0 要求 [[Section.Array]] 之前必须存在 [Section]
        var missingSectionToml = """
        Version = "2.6"

        [[Fancy.KeyCommand.Commands]]
        Key = "CustomFn1"
        Command = "test.bat"
        """;
        var ex = Assert.ThrowsAny<Exception>(() => configInterface.CreateConfigView(missingSectionToml));
        Assert.Contains("MissingIntermediateInTomlTableArraySpecException", (ex.InnerException ?? ex).GetType().FullName);
    }

    [Fact]
    public void V2_ScalarArrays_ParseAndSerializeRoundTrip()
    {
        var configInterface = HeadlessConfigLoader.LoadFromPacked(AquaMaiV2DllPath);
        var view = configInterface.CreateConfigView("""
        Names = ["alpha", "beta \"2\"", "中文"]
        Ports = [80, 443, 8080]
        Empty = []
        """);

        var configAssembly = configInterface.GetConfigParser().GetType().Assembly;
        var utilityType = configAssembly.GetType("AquaMai.Config.Utility")!;
        var serializerType = configAssembly.GetType("AquaMai.Config.ConfigSerializer")!;
        var parseMethod = utilityType.GetMethod("ParseTomlValue", [typeof(Type), view.GetType().GetField("root")!.FieldType.BaseType!])!;
        var serializeMethod = serializerType.GetMethod("SerializeTomlValue", BindingFlags.NonPublic | BindingFlags.Static)!;

        var root = view.GetType().GetField("root")!.GetValue(view)!;
        var getValueMethod = root.GetType().GetMethod("GetValue", [typeof(string)])!;

        var names = (string[])parseMethod.Invoke(null, [typeof(string[]), getValueMethod.Invoke(root, ["Names"])!])!;
        Assert.Equal(["alpha", "beta \"2\"", "中文"], names);

        var ports = (int[])parseMethod.Invoke(null, [typeof(int[]), getValueMethod.Invoke(root, ["Ports"])!])!;
        Assert.Equal([80, 443, 8080], ports);

        var empty = (string[])parseMethod.Invoke(null, [typeof(string[]), getValueMethod.Invoke(root, ["Empty"])!])!;
        Assert.Empty(empty);

        var serializedNames = (string)serializeMethod.Invoke(null, ["Test.Names", names])!;
        var serializedPorts = (string)serializeMethod.Invoke(null, ["Test.Ports", ports])!;
        var serializedEmpty = (string)serializeMethod.Invoke(null, ["Test.Empty", empty])!;

        Assert.Equal("[80, 443, 8080]", serializedPorts);
        Assert.Equal("[]", serializedEmpty);

        var view2 = configInterface.CreateConfigView($"Names = {serializedNames}");
        var root2 = view2.GetType().GetField("root")!.GetValue(view2)!;
        var names2 = (string[])parseMethod.Invoke(null, [typeof(string[]), getValueMethod.Invoke(root2, ["Names"])!])!;
        Assert.Equal(names, names2);
    }

    [Fact]
    public void V1_1_Dll_StillSupportedByNewLoader()
    {
        if (!File.Exists(AquaMaiV1DllPath))
        {
            return;
        }

        var configInterface = HeadlessConfigLoader.LoadFromPacked(AquaMaiV1DllPath);
        Assert.True(AquaMaiConfigDto.IsSupportedApiVersion(configInterface.ApiVersion));
        var config = configInterface.CreateConfig();
        var dto = AquaMaiConfigDto.From(config, null);
        Assert.NotEmpty(dto.Sections);
    }
}
