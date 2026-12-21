using PDFtoImage;
using PSMPE.Portal.Application.Members;
using PSMPE.Portal.Application.UnitTests.TestSupport;
using PSMPE.Portal.Domain.Entities;
using SkiaSharp;
using Xunit;

namespace PSMPE.Portal.Application.UnitTests.Members;

public class MembershipCertificateGeneratorTests
{
    private static CertificateData Sample(string name = "JUAN DELA CRUZ", string cls = "Regular Member", string certNo = "MC0000") => new(
        name, cls, certNo, "Issued this 23rd day of November, 2026", CertificateSettings.Defaults);

    private static SKBitmap Render(byte[] pdf)
    {
        using var stream = new MemoryStream(pdf);
#pragma warning disable CS0618 // the Index overload is not available in the pinned PDFtoImage 4.1.0 the way ToImage(page: int) is
        return Conversion.ToImage(stream, page: 0, options: new RenderOptions(Dpi: 72));
#pragma warning restore CS0618
    }

    [Fact]
    public void Generate_returns_a_single_letter_landscape_page()
    {
        var pdf = MembershipCertificateGenerator.Generate(Sample());

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        using var stream = new MemoryStream(pdf);
        Assert.Equal(1, Conversion.GetPageCount(stream));
        using var page = Render(pdf);
        Assert.Equal(792, page.Width);
        Assert.Equal(612, page.Height);
    }

    [Fact]
    public void Generate_draws_the_member_name_in_the_middle_of_the_page()
    {
        using var a = Render(MembershipCertificateGenerator.Generate(Sample("AAAAAAAAAA AAAAAAAAAA")));
        using var b = Render(MembershipCertificateGenerator.Generate(Sample("ZZZZZZZZZZ ZZZZZZZZZZ")));

        var differing = 0;
        for (var y = 235; y < 270; y++) // the name line, about 38-44% down the page
        {
            for (var x = 150; x < 650; x++)
            {
                if (a.GetPixel(x, y) != b.GetPixel(x, y)) differing++;
            }
        }

        Assert.True(differing > 200, $"name band barely changed between two names ({differing} pixels)");
    }

    [Fact]
    public void Generate_draws_the_logo_and_signatures()
    {
        using var page = Render(MembershipCertificateGenerator.Generate(Sample()));

        var logoInk = 0;
        for (var y = 50; y < 130; y++) for (var x = 60; x < 160; x++) if (page.GetPixel(x, y).Red < 240 || page.GetPixel(x, y).Green < 240) logoInk++;
        var signatureInk = 0;
        for (var y = 400; y < 490; y++) for (var x = 100; x < 260; x++) if (page.GetPixel(x, y).Red < 100) signatureInk++;

        Assert.True(logoInk > 1000, $"logo area looks empty ({logoInk})");
        Assert.True(signatureInk > 50, $"secretary signature area looks empty ({signatureInk})");
    }

    [Fact]
    public void Generate_with_very_long_name_and_class_still_fits_one_page()
    {
        var pdf = MembershipCertificateGenerator.Generate(Sample(
            string.Join(' ', Enumerable.Repeat("MAXIMILIANO-ALEJANDRO", 4)),
            "A Very Long Legacy Membership Class Name Indeed"));

        using var stream = new MemoryStream(pdf);
        Assert.Equal(1, Conversion.GetPageCount(stream));
    }

    [Fact]
    public async Task Settings_default_to_the_template_values_when_no_rows_exist()
    {
        using var db = TestDbContext.CreateInMemory();

        var settings = await CertificateSettings.GetAsync(db, CancellationToken.None);

        Assert.Equal("MP JOENHEL T. VILLAGARCIA", settings.SecretaryName);
        Assert.Equal("National Secretary", settings.SecretaryTitle);
        Assert.Equal("MP RICARDO D. TAYTAY", settings.PresidentName);
        Assert.Equal("National President", settings.PresidentTitle);
        Assert.StartsWith("Theme: ", settings.Theme);
        Assert.Contains("International Standard Recognition", settings.Theme);
    }

    [Fact]
    public async Task Settings_use_SystemConfig_overrides_and_ignore_blank_ones()
    {
        using var db = TestDbContext.CreateInMemory();
        db.SystemConfigs.AddRange(
            new SystemConfig { Key = "Certificate.Theme", Value = "Theme: “A new year”" },
            new SystemConfig { Key = "Certificate.PresidentName", Value = "MP NEW PRESIDENT" },
            new SystemConfig { Key = "Certificate.SecretaryName", Value = "   " });
        await db.SaveChangesAsync();

        var settings = await CertificateSettings.GetAsync(db, CancellationToken.None);

        Assert.Equal("Theme: “A new year”", settings.Theme);
        Assert.Equal("MP NEW PRESIDENT", settings.PresidentName);
        Assert.Equal("MP JOENHEL T. VILLAGARCIA", settings.SecretaryName); // blank row falls back
    }
}
