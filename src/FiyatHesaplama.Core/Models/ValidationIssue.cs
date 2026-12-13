namespace FiyatHesaplama.Core.Models;

public enum IssueSeverity
{
    /// <summary>Girdi kırmızı çerçeveli gösterilir ama hesap yapılır (ör. marj ≤ 0).</summary>
    Warning,

    /// <summary>Hesap yapılamaz (ör. adet ≤ 0, kur ≤ 0, satış üzerinden marj ≥ %100).</summary>
    Error,
}

/// <param name="Field">Girdi özelliğinin adı (nameof ile), arayüzde ilgili alanı işaretlemek için.</param>
public sealed record ValidationIssue(string Field, string Message, IssueSeverity Severity);

public sealed class PricingValidationException(IReadOnlyList<ValidationIssue> issues)
    : Exception(string.Join(" ", issues.Select(i => i.Message)))
{
    public IReadOnlyList<ValidationIssue> Issues { get; } = issues;
}
