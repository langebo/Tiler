using System.Xml.Linq;
using Tiler.Config;
using Xunit;

namespace Tiler.Tests.Config;

/// <summary>
/// Pins the shipped gschema.xml against ConfigDefaults: the file is what `gsettings list-keys` and
/// `gnome-tweaks` see, the table is what the binary serves when the schema is missing, and the two
/// must not drift (docs/features/settings-config.md).
/// </summary>
public sealed class SchemaFileTests
{
    private static readonly XElement Schema = XDocument.Load(SchemaPath())
        .Root!.Elements("schema").Single();

    [Fact]
    public void SchemaIdAndPath_MatchTheSpec()
    {
        Assert.Equal("dev.blange.tiler", Schema.Attribute("id")!.Value);
        Assert.Equal("/dev/blange/tiler/", Schema.Attribute("path")!.Value);
    }

    [Fact]
    public void KeySet_IsExactlyTheV1Keys()
    {
        string[] expected =
        [
            ConfigDefaults.EnabledPositionsKey,
            .. ConfigDefaults.Positions.Select(ConfigDefaults.KeyName),
            ConfigDefaults.HelperConsentKey,
            ConfigDefaults.HelperUuidKey,
            ConfigDefaults.HelperPromptLastDateKey,
            "log-level",
        ];

        Assert.Equal(expected.Order(), Keys().Select(key => key.Attribute("name")!.Value).Order());
    }

    [Fact]
    public void KeyTypes_MatchTheSpec()
    {
        Assert.Equal("as", TypeOf(ConfigDefaults.EnabledPositionsKey));
        Assert.All(ConfigDefaults.Positions, position => Assert.Equal("s", TypeOf(ConfigDefaults.KeyName(position))));
        Assert.Equal("b", TypeOf(ConfigDefaults.HelperConsentKey));
        Assert.Equal("s", TypeOf(ConfigDefaults.HelperUuidKey));
        Assert.Equal("s", TypeOf(ConfigDefaults.HelperPromptLastDateKey));
        Assert.Equal("s", TypeOf("log-level"));
    }

    [Fact]
    public void Defaults_MatchTheCode()
    {
        Assert.Equal(ConfigDefaults.EnabledPositions, TextArray(Default(ConfigDefaults.EnabledPositionsKey)));
        Assert.All(ConfigDefaults.Positions, position =>
            Assert.Equal(ConfigDefaults.Keybindings[position], Unquote(Default(ConfigDefaults.KeyName(position)))));
        Assert.Equal("false", Default(ConfigDefaults.HelperConsentKey));
        Assert.Equal(ConfigDefaults.HelperUuid, Unquote(Default(ConfigDefaults.HelperUuidKey)));
        Assert.Equal(ConfigDefaults.HelperPromptLastDate, Unquote(Default(ConfigDefaults.HelperPromptLastDateKey)));
        Assert.Equal("warn", Unquote(Default("log-level")));
    }

    private static IEnumerable<XElement> Keys() => Schema.Elements("key");

    private static XElement Key(string name) => Keys().Single(key => key.Attribute("name")!.Value == name);

    private static string TypeOf(string name) => Key(name).Attribute("type")!.Value;

    private static string Default(string name) => Key(name).Element("default")!.Value;

    private static string Unquote(string value) => value.Trim().Trim('\'');

    private static string[] TextArray(string value) => value.Trim().Trim('[', ']')
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(Unquote)
        .ToArray();

    private static string SchemaPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Tiler", "Config", "dev.blange.tiler.gschema.xml");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("src/Tiler/Config/dev.blange.tiler.gschema.xml is not above the test binary");
    }
}
