using PdfSharp.Fonts;

namespace YardLedger.Api.Statements;

internal sealed class StatementFontResolver : IFontResolver
{
    internal const string Family = "YardLedger Statement";
    private const string Regular = "YardLedger.LiberationSans.Regular";
    private const string Bold = "YardLedger.LiberationSans.Bold";

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
        string.Equals(familyName, Family, StringComparison.OrdinalIgnoreCase) && !isItalic
            ? new FontResolverInfo(isBold ? Bold : Regular, false, false) : null;

    public byte[]? GetFont(string faceName)
    {
        if (faceName is not (Regular or Bold)) return null;
        using var resource = typeof(StatementFontResolver).Assembly.GetManifestResourceStream(faceName)
            ?? throw new InvalidOperationException("Statement font resource is missing.");
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        return buffer.ToArray();
    }
}
