namespace HisabPro.Core.Inventory;

public static class ProductAttributeDefinitions
{
    public static IReadOnlyList<ProductAttributeDefinition> Parse(string input, out string? error)
    {
        var definitions = new List<ProductAttributeDefinition>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = input.Contains('\n') || input.Contains('\r')
            ? input.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var entry in entries)
        {
            var optionParts = entry.Split('=', 2, StringSplitOptions.TrimEntries);
            var definitionParts = optionParts[0].Split(':', 2, StringSplitOptions.TrimEntries);
            var name = definitionParts[0].Trim();
            var isRequired = name.EndsWith('!');
            if (isRequired)
            {
                name = name[..^1].Trim();
            }

            var dataType = definitionParts.Length == 2 ? definitionParts[1].ToLowerInvariant() : "text";
            if (dataType is not ("text" or "number" or "date" or "yes/no"))
            {
                error = $"Unsupported type “{dataType}” for {name}. Use text, number, date, or yes/no.";
                return [];
            }

            if (name.Length is 0 or > 60)
            {
                error = "Category attribute names must contain between 1 and 60 characters.";
                return [];
            }

            if (!names.Add(name))
            {
                error = $"The attribute “{name}” is listed more than once.";
                return [];
            }

            IReadOnlyList<string>? options = null;
            if (optionParts.Length == 2)
            {
                if (dataType != "text")
                {
                    error = $"Fixed dropdown options can only be used with text attribute “{name}”.";
                    return [];
                }

                var parsedOptions = optionParts[1]
                    .Split('|', StringSplitOptions.TrimEntries)
                    .ToArray();
                if (parsedOptions.Length is < 1 or > 100 ||
                    parsedOptions.Any(option => option.Length is 0 or > 80))
                {
                    error = $"Enter between 1 and 100 non-empty options (up to 80 characters each) for {name}.";
                    return [];
                }

                if (parsedOptions.Distinct(StringComparer.OrdinalIgnoreCase).Count() != parsedOptions.Length)
                {
                    error = $"The dropdown options for {name} must be unique.";
                    return [];
                }

                options = parsedOptions;
            }

            definitions.Add(new ProductAttributeDefinition(name, dataType, isRequired, options));
        }

        error = null;
        return definitions;
    }

    public static string Format(IEnumerable<ProductAttributeDefinition> definitions) =>
        string.Join(Environment.NewLine, definitions.Select(definition =>
            $"{definition.Name}{(definition.IsRequired ? "!" : string.Empty)}" +
            (definition.DataType == "text" ? string.Empty : $":{definition.DataType}") +
            (definition.Options is { Count: > 0 } options
                ? $"={string.Join("|", options)}"
                : string.Empty)));
}
