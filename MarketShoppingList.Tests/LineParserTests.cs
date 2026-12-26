using Xunit;

namespace MarketShoppingList.Tests;

public class LineParserTests
{
    [Theory]
    [InlineData("Iron Ore", "Iron Ore", 1)]
    [InlineData("2x Iron Ore", "Iron Ore", 2)]
    [InlineData("2 x Iron Ore", "Iron Ore", 2)]
    [InlineData("2xIron Ore", "Iron Ore", 2)]
    [InlineData("2 Iron Ore", "Iron Ore", 2)]
    [InlineData("1,000 Iron Ore", "Iron Ore", 1000)]
    [InlineData("2 Xelphatol Apple", "Xelphatol Apple", 2)]
    [InlineData("Iron Ore x3", "Iron Ore", 3)]
    [InlineData("Iron Ore X3", "Iron Ore", 3)]
    [InlineData("Iron Ore x 3", "Iron Ore", 3)]
    [InlineData("Iron Ore ×2", "Iron Ore", 2)]
    [InlineData("Iron Ore *2", "Iron Ore", 2)]
    [InlineData("Iron Ore (x3)", "Iron Ore", 3)]
    [InlineData("Iron Ore x1,000", "Iron Ore", 1000)]
    [InlineData("Iron Ore x0", "Iron Ore", 1)]
    [InlineData("Iron Ore x99999999999", "Iron Ore", 9999)]
    [InlineData("Savage Might Materia X", "Savage Might Materia X", 1)]
    [InlineData("Savage Might Materia X 3", "Savage Might Materia X", 3)]
    [InlineData("Savage Might Materia X x3", "Savage Might Materia X", 3)]
    public void ParsesNameAndQuantity(string line, string name, int quantity) =>
        Assert.Equal([new ParsedLine(name, quantity)], LineParser.Parse(line));

    [Fact]
    public void MergesRepeatedNamesAndSkipsBlankLines() =>
        Assert.Equal(
            [new ParsedLine("Iron Ore", 5), new ParsedLine("Copper Ore", 1)],
            LineParser.Parse("Iron Ore x3\r\n\r\nCopper Ore\niron ore x2"));
}
