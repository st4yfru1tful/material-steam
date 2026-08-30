using MaterialSteam.Steam.ValveKeyValues;

namespace MaterialSteam.Tests.Steam;

public sealed class ValveKeyValuesParserTests
{
    private readonly ValveKeyValuesParser _parser = new();

    [Fact]
    public void Parse_PreservesNestedObjectsDuplicatesCommentsAndEscapes()
    {
        const string text = """
            // line comment
            "root"
            {
                "path" "D:\\SteamLibrary\\common"
                "quote" "A \"quoted\" value"
                "line" "first\nsecond"
                "duplicate" "one"
                /* block comment */
                "duplicate" "two"
                unquoted value [$WIN32]
                "nested" { "answer" "42" }
            }
            """;

        var document = _parser.Parse(text);
        var root = Assert.IsType<ValveKeyValueObject>(document.Find("root"));

        Assert.Equal(@"D:\SteamLibrary\common", root.GetString("path"));
        Assert.Equal("A \"quoted\" value", root.GetString("quote"));
        Assert.Equal("first\nsecond", root.GetString("line"));
        Assert.Equal(["one", "two"], root.FindAll("duplicate").Select(entry => entry.Value).OfType<ValveKeyValueString>().Select(value => value.Value));
        Assert.Equal("value", root.GetString("unquoted"));
        Assert.Equal("42", root.GetObject("nested")?.GetString("answer"));
    }

    [Fact]
    public void Parse_RetainsUnknownBackslashEscapesForLegacyPaths()
    {
        var document = _parser.Parse("\"path\" \"C:\\Steam\\games\"");

        Assert.Equal(@"C:\Steam\games", document.GetString("path"));
    }

    [Fact]
    public void Parse_ReportsLineAndColumnForMalformedInput()
    {
        var exception = Assert.Throws<ValveKeyValuesParseException>(() =>
            _parser.Parse("\"root\"\n{\n  \"value\" \"unterminated"));

        Assert.True(exception.Line >= 3);
        Assert.True(exception.Column >= 3);
        Assert.Contains("Unterminated", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_AcceptsAnAnonymousOuterObjectAndUtf8Bom()
    {
        var document = _parser.Parse("\uFEFF{ \"name\" \"Steam\" }");

        Assert.Equal("Steam", document.GetString("name"));
    }
}
