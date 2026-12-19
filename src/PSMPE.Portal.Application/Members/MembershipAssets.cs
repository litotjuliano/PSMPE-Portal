namespace PSMPE.Portal.Application.Members;

/// <summary>
/// The images drawn on the membership ID card and certificate, embedded in this assembly so the
/// generators work the same on a dev machine and in the Docker image (no file paths to get wrong).
/// The signatures are pre-cleaned PNGs (cropped to the ink, paper made transparent) so they sit
/// cleanly over the certificate's watermark.
/// </summary>
public static class MembershipAssets
{
    private static readonly Lazy<byte[]> LogoBytes = new(() => Read("psmpe-logo.png"));
    private static readonly Lazy<byte[]> SecretaryBytes = new(() => Read("sig-secretary.png"));
    private static readonly Lazy<byte[]> PresidentBytes = new(() => Read("sig-president.png"));

    /// <summary>1588x1600 PNG on a white background - clip it to a circle where it sits on colour.</summary>
    public static byte[] Logo => LogoBytes.Value;
    public static byte[] SecretarySignature => SecretaryBytes.Value;
    public static byte[] PresidentSignature => PresidentBytes.Value;

    private static byte[] Read(string file)
    {
        using var stream = typeof(MembershipAssets).Assembly.GetManifestResourceStream($"Assets.{file}")
            ?? throw new InvalidOperationException($"Embedded resource 'Assets.{file}' was not found in the Application assembly.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
