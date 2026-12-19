namespace PSMPE.Portal.Application.Members;

/// <summary>
/// Hand-written Code 128 (subset B) encoder - printable ASCII only, which covers every membership
/// number PSMPE uses. Returns bar/space widths in modules rather than drawing, so the ID card can
/// scale it to whatever width it has.
/// </summary>
public static class Code128
{
    // Widths (bar, space, bar, space, bar, space) for symbols 0..105, then the 7-wide stop pattern.
    internal static readonly IReadOnlyList<string> Patterns = (
        "212222 222122 222221 121223 121322 131222 122213 122312 132212 221213 221312 231212 112232 122132 122231 113222 " +
        "123122 123221 223211 221132 221231 213212 223112 312131 311222 321122 321221 312212 322112 322211 212123 212321 " +
        "232121 111323 131123 131321 112313 132113 132311 211313 231113 231311 112133 112331 132131 113123 113321 133121 " +
        "313121 211331 231131 213113 213311 213131 311123 311321 331121 312113 312311 332111 314111 221411 431111 111224 " +
        "111422 121124 121421 141122 141221 112214 112412 122114 122411 142112 142211 241211 221114 413111 241112 134111 " +
        "111242 121142 121241 114212 124112 124211 411212 421112 421211 212141 214121 412121 111143 111341 131141 114113 " +
        "114311 411113 411311 113141 114131 311141 411131 211412 211214 211232 2331112").Split(' ');

    private const int StartB = 104;
    private const int Stop = 106;

    /// <summary>
    /// Alternating bar/space widths in modules, starting with a bar: start B, the data, the modulo-103
    /// checksum, then the stop pattern.
    /// </summary>
    /// <exception cref="ArgumentException">Empty, or a character outside printable ASCII (32-126).</exception>
    public static string Encode(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new ArgumentException("A barcode needs at least one character.", nameof(value));
        }

        var symbols = new List<int> { StartB };
        foreach (var ch in value)
        {
            if (ch < 32 || ch > 126)
            {
                throw new ArgumentException($"'{ch}' cannot be encoded in a Code 128-B barcode (printable ASCII only).", nameof(value));
            }

            symbols.Add(ch - 32);
        }

        long sum = StartB;
        for (var i = 1; i < symbols.Count; i++)
        {
            sum += (long)i * symbols[i];
        }

        symbols.Add((int)(sum % 103));
        symbols.Add(Stop);
        return string.Concat(symbols.Select(s => Patterns[s]));
    }
}
