using PSMPE.Portal.Application.Members;
using SkiaSharp;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

public class MembershipAssetsTests
{
    [Fact]
    public void Logo_is_the_high_resolution_png()
    {
        using var logo = SKBitmap.Decode(MembershipAssets.Logo);

        Assert.Equal(1588, logo.Width);
        Assert.Equal(1600, logo.Height);
    }

    [Theory]
    [InlineData("secretary")]
    [InlineData("president")]
    public void Signatures_decode_and_have_a_transparent_background(string who)
    {
        var bytes = who == "secretary" ? MembershipAssets.SecretarySignature : MembershipAssets.PresidentSignature;
        using var sig = SKBitmap.Decode(bytes);

        Assert.NotEqual(SKAlphaType.Opaque, sig.AlphaType);
        Assert.Equal(0, sig.GetPixel(0, 0).Alpha); // corner is paper, not ink
    }
}
