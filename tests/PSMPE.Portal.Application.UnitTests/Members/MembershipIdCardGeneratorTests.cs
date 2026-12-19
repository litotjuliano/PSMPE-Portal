using PSMPE.Portal.Application.Members;
using SkiaSharp;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

public class MembershipIdCardGeneratorTests
{
    private static IdCardData Sample(byte[]? photo = null, string idNumber = "0000") => new(
        "Cruz", "Juan", "Dela", ["San Francisco del Monte,", "Quezon City 1016"],
        idNumber, "07/02/2026", "07/02/2029", "Regular Member", photo);

    private static SKBitmap Decode(byte[] jpeg) => SKBitmap.Decode(jpeg);

    private static byte[] SolidJpeg(SKColor color, int w = 100, int h = 130)
    {
        using var bmp = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(color);
        using var image = SKImage.FromBitmap(bmp);
        return image.Encode(SKEncodedImageFormat.Jpeg, 95).ToArray();
    }

    [Fact]
    public void Generate_returns_a_1011x638_jpeg()
    {
        var bytes = MembershipIdCardGenerator.Generate(Sample());

        Assert.Equal(0xFF, bytes[0]);
        Assert.Equal(0xD8, bytes[1]);
        using var card = Decode(bytes);
        Assert.Equal(1011, card.Width);
        Assert.Equal(638, card.Height);
    }

    [Fact]
    public void Generate_without_a_photo_draws_the_placeholder()
    {
        using var card = Decode(MembershipIdCardGenerator.Generate(Sample()));

        var pixel = card.GetPixel(160, 300); // inside the photo frame, in the sky
        Assert.True(pixel.Blue > pixel.Red, "placeholder sky should be bluish, not white or red");
        Assert.NotEqual(255, (int)pixel.Red);
    }

    [Fact]
    public void Generate_with_a_photo_draws_it_inside_the_frame()
    {
        using var card = Decode(MembershipIdCardGenerator.Generate(Sample(SolidJpeg(SKColors.Red))));

        var pixel = card.GetPixel(160, 300);
        Assert.True(pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 80, $"expected red, got {pixel}");
    }

    [Fact]
    public void Generate_with_an_unreadable_photo_falls_back_to_the_placeholder()
    {
        var bytes = MembershipIdCardGenerator.Generate(Sample(new byte[] { 1, 2, 3, 4 }));

        using var card = Decode(bytes);
        Assert.Equal(1011, card.Width);
    }

    [Fact]
    public void Generate_with_very_long_text_keeps_the_card_size()
    {
        var data = new IdCardData(
            new string('W', 60), new string('W', 60), new string('W', 60),
            [new string('W', 120), new string('W', 120)], "PE0012", "07/02/2026", "07/02/2029",
            "A Very Long Membership Class Name That Should Shrink To Fit", null);

        using var card = Decode(MembershipIdCardGenerator.Generate(data));

        Assert.Equal(1011, card.Width);
        Assert.Equal(638, card.Height);
    }

    [Fact]
    public void Generate_draws_a_barcode_in_the_bottom_strip()
    {
        using var card = Decode(MembershipIdCardGenerator.Generate(Sample(idNumber: "PE0012")));

        var dark = 0;
        for (var x = 0; x < card.Width; x++)
        {
            if (card.GetPixel(x, 575).Red < 40) dark++;
        }

        Assert.True(dark > 100, $"expected barcode bars across the strip, found {dark} dark pixels");
    }

    [Fact]
    public void Generate_draws_a_qr_code_beside_the_name_block()
    {
        using var card = Decode(MembershipIdCardGenerator.Generate(Sample(idNumber: "PE0012")));

        // Top-right corner panel: white background with dark QR modules, including the finder-pattern corner.
        var dark = 0;
        for (var x = 860; x < 980; x++)
        {
            for (var y = 184; y < 300; y++)
            {
                if (card.GetPixel(x, y).Red < 40) dark++;
            }
        }

        Assert.True(dark > 1500, $"expected QR modules in the corner panel, found {dark} dark pixels");
    }

    [Fact]
    public void Generate_throws_for_an_id_number_the_barcode_cannot_encode()
    {
        Assert.Throws<ArgumentException>(() => MembershipIdCardGenerator.Generate(Sample(idNumber: "PÉ0012")));
    }
}
