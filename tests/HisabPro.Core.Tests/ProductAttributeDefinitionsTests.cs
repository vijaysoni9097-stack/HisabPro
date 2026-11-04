using HisabPro.Core.Inventory;
using Xunit;

namespace HisabPro.Core.Tests;

public sealed class ProductAttributeDefinitionsTests
{
    [Fact]
    public void ParsesCategoryFieldsWithDropdownOptionsAndRequiredSelections()
    {
        const string input = """
                             Brand=FabIndia|Biba|Other
                             Size!=S|M|L|XL
                             Color=Red|Blue|Black
                             Material
                             Weight:number
                             """;

        var definitions = ProductAttributeDefinitions.Parse(input, out var error);

        Assert.Null(error);
        Assert.Equal(5, definitions.Count);
        Assert.Equal(new[] { "FabIndia", "Biba", "Other" }, definitions[0].Options);
        Assert.True(definitions[1].IsRequired);
        Assert.Equal(new[] { "S", "M", "L", "XL" }, definitions[1].Options);
        Assert.Equal(new[] { "Red", "Blue", "Black" }, definitions[2].Options);
        Assert.Null(definitions[3].Options);
        Assert.Equal("number", definitions[4].DataType);
    }

    [Fact]
    public void FormatsAndParsesDropdownDefinitionsWithoutLosingChoices()
    {
        var definitions = ProductAttributeDefinitions.Parse(
            "Brand=FabIndia|Biba\nSize!=S|M|L",
            out var parseError);

        Assert.Null(parseError);
        var formatted = ProductAttributeDefinitions.Format(definitions);
        var reparsed = ProductAttributeDefinitions.Parse(formatted, out var formatError);

        Assert.Null(formatError);
        Assert.Equal(formatted, ProductAttributeDefinitions.Format(reparsed));
    }

    [Fact]
    public void ParsesLegacyCommaSeparatedFields()
    {
        var definitions = ProductAttributeDefinitions.Parse(
            "Grade!, Moisture:number, Harvest date:date",
            out var error);

        Assert.Null(error);
        Assert.Equal(3, definitions.Count);
        Assert.True(definitions[0].IsRequired);
        Assert.Equal("number", definitions[1].DataType);
        Assert.Equal("date", definitions[2].DataType);
    }

    [Fact]
    public void RejectsDuplicateDropdownOptionsAndDropdownsOnNonTextTypes()
    {
        _ = ProductAttributeDefinitions.Parse("Size=S|M|s", out var duplicateError);
        _ = ProductAttributeDefinitions.Parse("Weight:number=1|2", out var typeError);

        Assert.Contains("must be unique", duplicateError, StringComparison.Ordinal);
        Assert.Contains("only be used with text", typeError, StringComparison.Ordinal);
    }
}
