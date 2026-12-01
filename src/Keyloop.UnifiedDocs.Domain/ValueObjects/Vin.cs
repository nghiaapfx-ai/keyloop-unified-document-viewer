namespace Keyloop.UnifiedDocs.Domain.ValueObjects;

public sealed record Vin
{
    public Vin(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("VIN cannot be null or whitespace.", nameof(value));
        }

        var normalizedValue = value.Trim().ToUpperInvariant();
        if (normalizedValue.Length is < 5 or > 17 ||
            normalizedValue.Any(character => !char.IsAsciiLetterOrDigit(character)))
        {
            throw new ArgumentException("VIN must be an alphanumeric string of 5 to 17 characters.", nameof(value));
        }

        Value = normalizedValue;
    }

    public string Value { get; }

    public override string ToString() => Value;
}
