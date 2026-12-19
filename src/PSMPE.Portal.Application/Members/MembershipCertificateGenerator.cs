using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PSMPE.Portal.Application.Members;

/// <summary>Everything printed on a membership certificate, already worded (see MembershipDocumentRules).</summary>
/// <param name="FullName">Uppercase, no middle name - as on the template.</param>
/// <param name="IssuedLine">"Issued this 23rd day of November, 2026" - the rest of the sentence is fixed.</param>
public record CertificateData(string FullName, string ClassLabel, string CertificateNo, string IssuedLine, CertificateSettings Settings);

/// <summary>
/// Renders the membership certificate as a one-page Letter-landscape vector PDF (text stays sharp at any zoom,
/// unlike the old scanned template). The layout is the one the owner approved from the mockup in
/// docs/superpowers/specs/mockups/ - a future redesign replaces this file only. On Linux it needs Liberation
/// Serif (Times New Roman stand-in) - see the WebAPI Dockerfile.
/// </summary>
public static class MembershipCertificateGenerator
{
    private const string Blue = "#1F2FD0";
    private const string Red = "#C00000";
    private const string Maroon = "#7A0C0C";
    private const string Ink = "#111111";

    static MembershipCertificateGenerator()
    {
        // Community licence, as the rest of the app's QuestPDF use; set here so the generator works standalone.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] Generate(CertificateData data)
    {
        var settings = data.Settings;
        var className = data.ClassLabel.ToUpperInvariant();

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.Letter.Landscape());
            page.Margin(26);
            page.DefaultTextStyle(t => t.FontFamily("Times New Roman", "Liberation Serif").FontColor(Ink));

            // Double border: a heavy outer line and a hairline inside it.
            page.Content().Border(2.2f).BorderColor(Blue).Padding(3).Border(0.7f).BorderColor(Blue).Layers(layers =>
            {
                layers.Layer().AlignCenter().AlignMiddle().Text("PSMPE").FontSize(200).Bold().FontColor("#E8F1FA");

                layers.PrimaryLayer().PaddingHorizontal(34).PaddingVertical(22).Column(column =>
                {
                    column.Item().Row(row =>
                    {
                        row.ConstantItem(104).Image(MembershipAssets.Logo).FitArea();
                        row.RelativeItem().PaddingLeft(18).Column(header =>
                        {
                            header.Item().Text("PHILIPPINES SOCIETY OF MASTER PLUMBERS").FontSize(22).Bold().FontColor(Blue);
                            header.Item().Text("AND PLUMBING ENGINEERS (PSMPE), INC.").FontSize(22).Bold().FontColor(Blue);
                            header.Item().PaddingTop(2).Text("Formerly: Philippines Society of Plumbing Engineers (PSPE), Inc.").FontSize(12).Bold().FontColor(Blue);
                            header.Item().Text("PRC - Accredited CPD Provider for Plumbing-Accreditation No. 2009-002").FontSize(13).Bold().FontColor(Red);
                        });
                    });

                    column.Item().PaddingTop(18).PaddingLeft(6).Text($"NO. {data.CertificateNo}").FontSize(27).Bold().FontColor(Maroon);

                    column.Item().PaddingTop(26).PaddingHorizontal(26).Text(text =>
                    {
                        text.AlignCenter();
                        text.DefaultTextStyle(s => s.FontSize(13.5f).Bold().LineHeight(1.35f));
                        text.Span("Be it known that  ");
                        text.Span(data.FullName).FontSize(FitNameSize(data.FullName)).FontColor(Blue).Underline();
                        text.Span("  is a Bonafide ");
                        text.Span($"{className} of the Philippines Society of Master Plumbers and Plumbing Engineers with ");
                        text.Span($"Membership Certificate No. {data.CertificateNo}").Underline();
                        text.Span(", and is entitled to all Rights and Privileges provided for in its Constitution and By-Laws.");
                    });

                    column.Item().PaddingTop(20).PaddingHorizontal(26).Text(text =>
                    {
                        text.AlignCenter();
                        text.DefaultTextStyle(s => s.FontSize(13.5f).Bold().LineHeight(1.35f));
                        text.Span($"{data.IssuedLine} at the PSMPE Office, 4/F RCDC Bldg., 154 Roosevelt Avenue, Cor. SFDM, Barangay Paraiso, Quezon City.");
                    });

                    column.Item().Height(14);
                    column.Item().ExtendVertical().AlignBottom().Column(bottom =>
                    {
                        bottom.Item().PaddingHorizontal(30).Row(row =>
                        {
                            row.RelativeItem().AlignLeft().Element(c => Signatory(c, MembershipAssets.SecretarySignature, settings.SecretaryName, settings.SecretaryTitle));
                            row.RelativeItem().AlignRight().Element(c => Signatory(c, MembershipAssets.PresidentSignature, settings.PresidentName, settings.PresidentTitle));
                        });

                        bottom.Item().PaddingTop(14).AlignCenter().Text(BalanceInTwoLines(settings.Theme))
                            .FontSize(11).Bold().Italic().FontColor(Blue).AlignCenter();
                    });
                });
            });
        })).GeneratePdf();
    }

    private static void Signatory(IContainer container, byte[] signature, string name, string title) =>
        container.Column(column =>
        {
            column.Item().AlignCenter().Height(84).Image(signature).FitArea();
            column.Item().AlignCenter().Text(name).FontSize(13).Bold();
            column.Item().AlignCenter().Text(title).FontSize(11.5f).Italic();
        });

    /// <summary>The name is the headline of the certificate; shrink it as it gets longer so it stays on one or two lines.</summary>
    private static float FitNameSize(string name) => name.Length switch { <= 24 => 24f, <= 36 => 20f, <= 52 => 17f, _ => 14f };

    /// <summary>Splits a long line at the space nearest its middle so the theme wraps into two even lines
    /// instead of leaving a single orphan word.</summary>
    private static string BalanceInTwoLines(string line)
    {
        if (line.Length <= 90)
        {
            return line;
        }

        var middle = line.Length / 2;
        var left = line.LastIndexOf(' ', middle);
        var right = line.IndexOf(' ', middle);
        var split = left < 0 ? right : right < 0 ? left : (middle - left <= right - middle ? left : right);
        return split < 0 ? line : line[..split] + "\n" + line[(split + 1)..];
    }
}
