using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Application.UseCases.GetUnifiedDocuments;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Tests.Unit;

public sealed class VinAndNormalizerTests
{
    [Fact]
    public void Vin_trims_and_uppercases_input()
    {
        var vin = new Vin("  abC123  ");

        Assert.Equal("ABC123", vin.Value);
        Assert.Equal("ABC123", vin.ToString());
    }

    [Theory]
    [InlineData("ABCDE")]
    [InlineData("ABCDEFGHIJKLMNOPQ")]
    public void Vin_accepts_length_boundaries(string value)
    {
        Assert.Equal(value, new Vin(value).Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("AB12")]
    [InlineData("ABCDEFGHIJKLMNOPQR")]
    [InlineData("ABC-123")]
    public void Vin_rejects_invalid_input(string? value)
    {
        Assert.Throws<ArgumentException>(() => new Vin(value!));
    }

    [Fact]
    public void Normalizer_qualifies_duplicate_external_ids_and_normalizes_utc()
    {
        var vin = new Vin("abc123");
        var createdAt = new DateTimeOffset(2025, 4, 3, 10, 0, 0, TimeSpan.FromHours(2));
        var rawDocument = new RawExternalDocument("DOC-101", "Invoice", "Invoice", createdAt);

        var sales = DocumentNormalizer.Normalize(new[] { rawDocument }, DocumentSource.Sales, vin).Single();
        var service = DocumentNormalizer.Normalize(new[] { rawDocument }, DocumentSource.Service, vin).Single();

        Assert.Equal("SALES:DOC-101", sales.Id);
        Assert.Equal("SERVICE:DOC-101", service.Id);
        Assert.NotEqual(sales.Id, service.Id);
        Assert.Equal(createdAt.ToUniversalTime(), sales.CreatedAtUtc);
        Assert.Equal(TimeSpan.Zero, sales.CreatedAtUtc.Offset);
    }

    [Fact]
    public void Normalizer_sorts_documents_newest_first_and_uses_epoch_for_missing_time()
    {
        var vin = new Vin("ABC123");
        var documents = new[]
        {
            new RawExternalDocument("OLDER", "Invoice", "Older", DateTimeOffset.Parse("2025-01-01T10:00:00+02:00")),
            new RawExternalDocument("NEWER", "Contract", "Newer", DateTimeOffset.Parse("2025-01-02T10:00:00-03:00")),
            new RawExternalDocument("MISSING", "Other", "Missing", null)
        };

        var normalized = DocumentNormalizer.Normalize(documents, DocumentSource.Sales, vin);

        Assert.Equal(new[] { "SALES:NEWER", "SALES:OLDER", "SALES:MISSING" }, normalized.Select(document => document.Id));
        Assert.Equal(DateTimeOffset.UnixEpoch, normalized[^1].CreatedAtUtc);
        Assert.All(normalized, document => Assert.Equal(TimeSpan.Zero, document.CreatedAtUtc.Offset));
    }
}
