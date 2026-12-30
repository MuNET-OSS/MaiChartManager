using System.Reflection;
using System.Text.Json;
using AquaMai.Config.Dto;
using AquaMai.Config.HeadlessLoader;
using AquaMai.Config.Interfaces;

namespace MaiChartManager.Tests.Controllers.Mod;

public sealed class EnvFileFactAttribute : FactAttribute
{
    public EnvFileFactAttribute(string envVarName)
    {
        var path = Environment.GetEnvironmentVariable(envVarName);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Skip = $"Set {envVarName} to an existing AquaMai.dll path to run this integration test.";
        }
    }
}

public class AquaMaiArrayConfigTests
{
    private const string EnvV2Dll = "AQUAMAI_V2_DLL";
    private const string EnvV1Dll = "AQUAMAI_V1_DLL";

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
    public void From_BuildsArrayElementForClassStructAndScalarArrays()
    {
        var config = new FakeConfig(
            new FakeSection("Test.Arrays",
            [
                new FakeEntry("Test.Arrays.ClassItems", "ClassItems", typeof(SampleClassItem[])),
                new FakeEntry("Test.Arrays.StructItems", "StructItems", typeof(SampleStructItem[])),
                new FakeEntry("Test.Arrays.Tags", "Tags", typeof(string[])),
                new FakeEntry("Test.Arrays.Ports", "Ports", typeof(int[])),
            ]));

        var dto = AquaMaiConfigDto.From(config, null);
        var section = Assert.Single(dto.Sections);

        var classEntry = Assert.Single(section.Entries, e => e.Name == "ClassItems");
        Assert.NotNull(classEntry.ArrayElement?.Fields);
        Assert.Equal(["Name", "URLValue"], classEntry.ArrayElement!.Fields!.Select(f => f.Name).ToArray());
        Assert.True(classEntry.ArrayElement.DefaultValue.TryGetProperty("urlValue", out _));

        // 值类型 struct 没有显式无参构造函数，也必须识别为结构体数组
        var structEntry = Assert.Single(section.Entries, e => e.Name == "StructItems");
        Assert.NotNull(structEntry.ArrayElement?.Fields);
        Assert.Equal(["Code", "Enabled"], structEntry.ArrayElement!.Fields!.Select(f => f.Name).ToArray());

        var deserializedStruct = (SampleStructItem[])AquaMaiConfigDto.DeserializeValue(
            JsonDocument.Parse("""[{"code": 42, "enabled": true}]""").RootElement,
            typeof(SampleStructItem[]))!;
        Assert.Single(deserializedStruct);
        Assert.Equal(42, deserializedStruct[0].code);
        Assert.True(deserializedStruct[0].enabled);

        var deserializedClass = (SampleClassItem[])AquaMaiConfigDto.DeserializeValue(
            JsonDocument.Parse("""[{"name": "a", "urlValue": "https://example.com"}]""").RootElement,
            typeof(SampleClassItem[]))!;
        Assert.Single(deserializedClass);
        Assert.Equal("https://example.com", deserializedClass[0].URLValue);

        Assert.True(AquaMaiConfigDto.AreValuesEqual(new[] { "a", "b" }, new[] { "a", "b" }));
        Assert.False(AquaMaiConfigDto.AreValuesEqual(new[] { "a", "b" }, new[] { "b", "a" }));

        var tagsEntry = Assert.Single(section.Entries, e => e.Name == "Tags");
        Assert.NotNull(tagsEntry.ArrayElement);
        Assert.Null(tagsEntry.ArrayElement!.Fields);
        Assert.Equal("", tagsEntry.ArrayElement.DefaultValue.GetString());

        var portsEntry = Assert.Single(section.Entries, e => e.Name == "Ports");
        Assert.NotNull(portsEntry.ArrayElement);
        Assert.Null(portsEntry.ArrayElement!.Fields);
        Assert.Equal(0, portsEntry.ArrayElement.DefaultValue.GetInt32());
    }

    [EnvFileFact(EnvV2Dll)]
    public void V2_KeyCommand_DtoAndRoundTrip()
    {
        var dllPath = Environment.GetEnvironmentVariable(EnvV2Dll)!;
        var configInterface = HeadlessConfigLoader.LoadFromPacked(dllPath);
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

    [EnvFileFact(EnvV2Dll)]
    public void V2_ScalarArrays_ParseAndSerializeRoundTrip()
    {
        var dllPath = Environment.GetEnvironmentVariable(EnvV2Dll)!;
        var configInterface = HeadlessConfigLoader.LoadFromPacked(dllPath);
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

    [EnvFileFact(EnvV1Dll)]
    public void V1_1_Dll_StillSupportedByNewLoader()
    {
        var dllPath = Environment.GetEnvironmentVariable(EnvV1Dll)!;
        var configInterface = HeadlessConfigLoader.LoadFromPacked(dllPath);
        Assert.True(AquaMaiConfigDto.IsSupportedApiVersion(configInterface.ApiVersion));
        var config = configInterface.CreateConfig();
        var dto = AquaMaiConfigDto.From(config, null);
        Assert.NotEmpty(dto.Sections);
    }

    [AttributeUsage(AttributeTargets.Field)]
    private sealed class FakeConfigEntryAttribute(string nameZh) : Attribute, IConfigEntryAttribute
    {
        public IConfigComment Comment { get; } = new FakeComment(nameZh);
        public bool HideWhenDefault => false;
    }

    private sealed class FakeComment(string nameZh) : IConfigComment
    {
        public string CommentEn { get; init; } = "";
        public string CommentZh { get; init; } = "";
        public string NameZh { get; } = nameZh;
        public string GetLocalized(string lang) => lang == "zh" ? CommentZh : CommentEn;
    }

    private sealed class FakeSectionAttribute : IConfigSectionAttribute
    {
        public IConfigComment Comment { get; } = new FakeComment("测试");
        public bool ExampleHidden => false;
        public bool DefaultOn => false;
        public bool AlwaysEnabled => false;
    }

    public sealed class SampleClassItem
    {
        [FakeConfigEntry("名称")]
        public string name = "";

        [FakeConfigEntry("地址")]
        public string URLValue = "";
    }

    public struct SampleStructItem
    {
        [FakeConfigEntry("代码")]
        public int code;

        [FakeConfigEntry("启用")]
        public bool enabled;
    }

    private sealed class FakeField(string name, Type fieldType) : IReflectionField
    {
        public string Name { get; } = name;
        public Type FieldType { get; } = fieldType;
        public T GetCustomAttribute<T>() where T : Attribute => throw new NotSupportedException();
        public object GetValue(object objIsNull) => throw new NotSupportedException();
        public void SetValue(object objIsNull, object value) => throw new NotSupportedException();
    }

    private sealed class FakeType(string fullName) : IReflectionType
    {
        public string FullName { get; } = fullName;
        public string Namespace => "AquaMai.Mods.Test";
        public T GetCustomAttribute<T>() where T : Attribute => throw new NotSupportedException();
        public IReflectionField[] GetFields(BindingFlags bindingAttr) => [];
    }

    private sealed class FakeEntry(string path, string name, Type fieldType) : IReflectionManager.IEntry
    {
        public string Path { get; } = path;
        public string Name { get; } = name;
        public IReflectionField Field { get; } = new FakeField(name, fieldType);
        public IConfigEntryAttribute Attribute { get; init; } = new FakeConfigEntryAttribute(name);
    }

    private sealed class FakeSection(string path, List<IReflectionManager.IEntry> entries) : IReflectionManager.ISection
    {
        public string Path { get; } = path;
        public IReflectionType Type { get; } = new FakeType(path);
        public List<IReflectionManager.IEntry> Entries { get; } = entries;
        public IConfigSectionAttribute Attribute { get; init; } = new FakeSectionAttribute();
    }

    private sealed class FakeEntryState(object defaultValue) : IConfig.IEntryState
    {
        public bool IsDefault => true;
        public object DefaultValue { get; } = defaultValue;
        public object Value { get; set; } = defaultValue;
    }

    private sealed class FakeSectionState : IConfig.ISectionState
    {
        public bool IsDefault { get; set; } = true;
        public bool DefaultEnabled => false;
        public bool Enabled { get; set; }
    }

    private sealed class FakeReflectionManager(IEnumerable<IReflectionManager.ISection> sections) : IReflectionManager
    {
        private readonly List<IReflectionManager.ISection> _sections = sections.ToList();
        public IEnumerable<IReflectionManager.ISection> Sections => _sections;
        public IEnumerable<IReflectionManager.IEntry> Entries => _sections.SelectMany(s => s.Entries);
        public bool ContainsSection(string path) => _sections.Any(s => s.Path == path);
        public bool TryGetSection(string path, out IReflectionManager.ISection section) => throw new NotSupportedException();
        public bool TryGetSection(Type type, out IReflectionManager.ISection section) => throw new NotSupportedException();
        public IReflectionManager.ISection GetSection(string path) => _sections.Single(s => s.Path == path);
        public IReflectionManager.ISection GetSection(Type type) => throw new NotSupportedException();
        public bool ContainsEntry(string path) => Entries.Any(e => e.Path == path);
        public bool TryGetEntry(string path, out IReflectionManager.IEntry entry) => throw new NotSupportedException();
        public IReflectionManager.IEntry GetEntry(string path) => Entries.Single(e => e.Path == path);
    }

    private sealed class FakeConfig(params IReflectionManager.ISection[] sections) : IConfig
    {
        private readonly Dictionary<string, IConfig.ISectionState> _sectionStates =
            sections.ToDictionary(s => s.Path, _ => (IConfig.ISectionState)new FakeSectionState());
        private readonly Dictionary<string, IConfig.IEntryState> _entryStates =
            sections.SelectMany(s => s.Entries).ToDictionary(
                e => e.Path,
                e => (IConfig.IEntryState)new FakeEntryState(Array.CreateInstance(e.Field.FieldType.GetElementType()!, 0)));

        public IReflectionManager ReflectionManager { get; } = new FakeReflectionManager(sections);
        public IConfig.ISectionState GetSectionState(IReflectionManager.ISection section) => _sectionStates[section.Path];
        public IConfig.ISectionState GetSectionState(Type type) => throw new NotSupportedException();
        public void SetSectionEnabled(IReflectionManager.ISection section, bool enabled) => _sectionStates[section.Path].Enabled = enabled;
        public IConfig.IEntryState GetEntryState(IReflectionManager.IEntry entry) => _entryStates[entry.Path];
        public void SetEntryValue(IReflectionManager.IEntry entry, object value) => _entryStates[entry.Path].Value = value;
    }
}
