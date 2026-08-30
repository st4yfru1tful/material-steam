using System.Collections;

namespace MaterialSteam.Steam.ValveKeyValues;

public abstract record ValveKeyValue;

public sealed record ValveKeyValueString(string Value) : ValveKeyValue
{
    public override string ToString() => Value;
}

public sealed record ValveKeyValueProperty(string Key, ValveKeyValue Value);

public sealed record ValveKeyValueObject : ValveKeyValue, IReadOnlyList<ValveKeyValueProperty>
{
    private readonly IReadOnlyList<ValveKeyValueProperty> _properties;

    public ValveKeyValueObject(IEnumerable<ValveKeyValueProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        _properties = properties.ToArray();
    }

    public int Count => _properties.Count;

    public ValveKeyValueProperty this[int index] => _properties[index];

    public IEnumerable<ValveKeyValueProperty> FindAll(string key) =>
        _properties.Where(property => string.Equals(property.Key, key, StringComparison.OrdinalIgnoreCase));

    public ValveKeyValue? Find(string key) => FindAll(key).FirstOrDefault()?.Value;

    public string? GetString(string key) => (Find(key) as ValveKeyValueString)?.Value;

    public ValveKeyValueObject? GetObject(string key) => Find(key) as ValveKeyValueObject;

    public bool TryGetString(string key, out string value)
    {
        value = GetString(key) ?? string.Empty;
        return Find(key) is ValveKeyValueString;
    }

    public bool TryGetObject(string key, out ValveKeyValueObject value)
    {
        value = GetObject(key) ?? new ValveKeyValueObject([]);
        return Find(key) is ValveKeyValueObject;
    }

    public IEnumerator<ValveKeyValueProperty> GetEnumerator() => _properties.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class ValveKeyValuesParseException : FormatException
{
    public ValveKeyValuesParseException(string message, int offset, int line, int column)
        : base($"{message} (line {line}, column {column}, offset {offset}).")
    {
        Offset = offset;
        Line = line;
        Column = column;
    }

    public int Offset { get; }

    public int Line { get; }

    public int Column { get; }
}
