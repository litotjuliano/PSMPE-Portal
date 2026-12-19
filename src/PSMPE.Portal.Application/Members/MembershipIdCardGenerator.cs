using SkiaSharp;

namespace PSMPE.Portal.Application.Members;

/// <summary>Everything printed on a membership ID card, already worded (see MembershipDocumentRules).</summary>
/// <param name="AddressLines">At most two lines are drawn.</param>
/// <param name="Photo">The member's photo (any image format SkiaSharp reads); null or unreadable draws the placeholder.</param>
public record IdCardData(
    string LastName, string FirstName, string? MiddleName, string[] AddressLines,
    string IdNumber, string MemberSince, string ValidUntil, string ClassLabel, byte[]? Photo);

/// <summary>
/// Renders the membership ID card: a 1011x638 px JPEG (CR80, 85.6x54 mm at 300 dpi). The layout is the one
/// the owner approved from the mockup in docs/superpowers/specs/mockups/ - a future redesign replaces this
/// file only. Like ReceiptGenerator it is a pure renderer; on Linux it needs fontconfig and Liberation
/// fonts (Arial / Arial Narrow stand-ins) - see the WebAPI Dockerfile.
/// </summary>
public static class MembershipIdCardGenerator
{
    private const int Width = 1011;
    private const int Height = 638;

    private static readonly SKColor Red = new(0xB3, 0x1B, 0x25);
    private static readonly SKColor Blue = new(0x1F, 0x3F, 0xB8);
    private static readonly SKColor Navy = new(0x1B, 0x2A, 0x4A);
    private static readonly SKColor DateRed = new(0xE8, 0x20, 0x2A);

    /// <exception cref="ArgumentException">The ID number cannot be encoded as a Code 128-B barcode.</exception>
    public static byte[] Generate(IdCardData data)
    {
        // Encode first so an unprintable ID fails before any drawing work.
        var bars = Code128.Encode(data.IdNumber);

        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);

        DrawBackground(canvas);
        DrawHeader(canvas);
        DrawPhoto(canvas, data.Photo);
        DrawFields(canvas, data);
        DrawBandAndBarcode(canvas, data.ClassLabel, bars);

        using var image = SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        return jpeg.ToArray();
    }

    private static void DrawBackground(SKCanvas canvas)
    {
        using (var wash = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(0, Height), new SKColor[] { SKColors.White, new SKColor(0xDD, 0xEA, 0xF8) }, null, SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawRect(0, 0, Width, Height, wash);
        }

        // Soft blue / green / red glows echoing the logo's three colours.
        Glow(canvas, 520, 300, 330, new SKColor(0x8C, 0xA6, 0xEE, 120));
        Glow(canvas, 90, 560, 230, new SKColor(0x3C, 0xDC, 0x50, 70));
        Glow(canvas, 930, 520, 220, new SKColor(0xF0, 0x40, 0x40, 60));
    }

    private static void Glow(SKCanvas canvas, float x, float y, float radius, SKColor color)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(new SKPoint(x, y), radius, new SKColor[] { color, color.WithAlpha(0) }, null, SKShaderTileMode.Clamp),
        };
        canvas.DrawCircle(x, y, radius, paint);
    }

    private static void DrawHeader(SKCanvas canvas)
    {
        // The logo PNG has a white background, so it is clipped to a circle with a white rim.
        using (var logo = SKBitmap.Decode(MembershipAssets.Logo))
        using (var rim = new SKPaint { Color = SKColors.White, IsAntialias = true })
        using (var smooth = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
        {
            canvas.DrawCircle(70, 70, 62, rim);
            canvas.Save();
            using (var clip = new SKPath())
            {
                clip.AddCircle(70, 70, 60);
                canvas.ClipPath(clip, SKClipOperation.Intersect, true);
            }

            canvas.DrawBitmap(logo, new SKRect(8, 8, 132, 8 + 124f * logo.Height / logo.Width), smooth);
            canvas.Restore();
        }

        Text(canvas, "PHILIPPINES SOCIETY OF MASTER PLUMBERS AND PLUMBING ENGINEERS (PSMPE), INC.", 142, 56, 850, Red, 34, "Arial Narrow", shadow: true);
        Text(canvas, "ACCREDITED PROFESSIONAL ORGANIZATION (APO) FOR MASTER PLUMBERS", 142, 90, 850, Blue, 26, "Arial Narrow");
        Text(canvas, "4/F RCDC Bldg., 154 Roosevelt Ave., Cor., SFDM, Quezon City", 142, 120, 850, Navy, 25, bold: false);
        Text(canvas, "Tel:(02) 8526-4833    Email: pspe_secretariat@yahoo.com.ph", 142, 148, 850, Navy, 25, bold: false);

        var strip = string.Concat(Enumerable.Repeat("PHILIPPINES SOCIETY OF MASTER PLUMBERS AND PLUMBING ENGINEERS  ", 3));
        Text(canvas, strip, 4, 171, 1003, new SKColor(0x33, 0x33, 0x33), 13, "Arial Narrow");
    }

    private static void DrawPhoto(SKCanvas canvas, byte[]? photoBytes)
    {
        using (var frame = new SKPaint { Color = new SKColor(0x9A, 0xA3, 0xB5), IsAntialias = true })
        {
            canvas.DrawRoundRect(46, 178, 224, 270, 4, 4, frame);
        }

        var inner = new SKRect(51, 183, 265, 443);
        canvas.Save();
        canvas.ClipRect(inner);

        using var photo = TryDecode(photoBytes);
        if (photo is null)
        {
            DrawPlaceholder(canvas, inner);
        }
        else
        {
            // Cover-crop: fill the frame, trimming whichever side overflows.
            var scale = Math.Max(inner.Width / photo.Width, inner.Height / photo.Height);
            var srcW = inner.Width / scale;
            var srcH = inner.Height / scale;
            var src = new SKRect((photo.Width - srcW) / 2, (photo.Height - srcH) / 2, (photo.Width + srcW) / 2, (photo.Height + srcH) / 2);
            using var smooth = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.DrawBitmap(photo, src, inner, smooth);
        }

        canvas.Restore();
    }

    /// <summary>SKBitmap.Decode(byte[]) throws on bytes that are not an image; a corrupt upload must not break the card.
    /// SKCodec.Create returns null instead, so the placeholder is drawn.</summary>
    private static SKBitmap? TryDecode(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
        {
            return null;
        }

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        return codec is null ? null : SKBitmap.Decode(codec);
    }

    private static void DrawPlaceholder(SKCanvas canvas, SKRect area)
    {
        using var sky = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, area.Top), new SKPoint(0, area.Bottom), new SKColor[] { new SKColor(0xBF, 0xE3, 0xF9), new SKColor(0xE6, 0xF4, 0xFD) }, null, SKShaderTileMode.Clamp),
        };
        canvas.DrawRect(area, sky);
        using var hill = new SKPaint { Color = new SKColor(0x7C, 0xA3, 0x1C), IsAntialias = true };
        canvas.DrawOval(150, 470, 130, 70, hill);
    }

    private static void DrawFields(SKCanvas canvas, IdCardData data)
    {
        Row(canvas, "LAST NAME", data.LastName.ToUpperInvariant(), 202, SKColors.Black, 34);
        Row(canvas, "FIRST NAME", data.FirstName.ToUpperInvariant(), 240, SKColors.Black, 34);
        Row(canvas, "MIDDLE NAME", (data.MiddleName ?? string.Empty).ToUpperInvariant(), 278, SKColors.Black, 34);

        Label(canvas, "ADDRESS", 312);
        for (var i = 0; i < Math.Min(2, data.AddressLines.Length); i++)
        {
            Text(canvas, data.AddressLines[i], 548, 316 + i * 28, 440, SKColors.Black, 25);
        }

        Row(canvas, "ID NUMBER", data.IdNumber, 384, SKColors.Black, 30);
        Row(canvas, "MEMBER SINCE", data.MemberSince, 419, DateRed, 30);
        Row(canvas, "VALID UNTIL", data.ValidUntil, 451, DateRed, 30);
    }

    private static void Row(SKCanvas canvas, string label, string value, float baseline, SKColor valueColor, float valueSize)
    {
        Label(canvas, label, baseline);
        Text(canvas, value, 548, baseline, 440, valueColor, valueSize);
    }

    private static void Label(SKCanvas canvas, string label, float baseline)
    {
        Text(canvas, label, 285, baseline, 215, Navy, 22);

        using var arrow = new SKPaint { Color = new SKColor(0x2B, 0x56, 0xB8), IsAntialias = true };
        using var triangle = new SKPath();
        triangle.MoveTo(517, baseline - 16);
        triangle.LineTo(517, baseline + 2);
        triangle.LineTo(530, baseline - 7);
        triangle.Close();
        canvas.DrawPath(triangle, arrow);
    }

    private static void DrawBandAndBarcode(SKCanvas canvas, string classLabel, string bars)
    {
        using (var band = new SKPaint { Color = new SKColor(0x2B, 0x4D, 0xA2), IsAntialias = true })
        {
            canvas.DrawRect(28, 464, 952, 70, band);
        }

        Text(canvas, classLabel.ToUpperInvariant(), 504, 517, 900, SKColors.White, 56, align: SKTextAlign.Center);

        // Integer module width so bars stay crisp; centred, with the quiet zone this leaves either side.
        var modules = bars.Sum(c => c - '0');
        var moduleWidth = Math.Max(1, 930 / modules);
        var x = (Width - modules * moduleWidth) / 2f;
        using var black = new SKPaint { Color = SKColors.Black };
        var isBar = true;
        foreach (var c in bars)
        {
            var w = (c - '0') * moduleWidth;
            if (isBar)
            {
                canvas.DrawRect(x, 542, w, 70, black);
            }

            x += w;
            isBar = !isBar;
        }

        Text(canvas, "www.psmpe.com", Width / 2f, 631, 300, new SKColor(0x22, 0x22, 0x22), 15, align: SKTextAlign.Center);
    }

    /// <summary>Draws text that shrinks until it fits <paramref name="maxWidth"/> (never below 10 px), so long
    /// names and addresses can't run off the card.</summary>
    private static void Text(
        SKCanvas canvas, string text, float x, float baseline, float maxWidth, SKColor color, float size,
        string family = "Arial", bool bold = true, SKTextAlign align = SKTextAlign.Left, bool shadow = false)
    {
        using var paint = new SKPaint
        {
            Color = color, TextSize = size, IsAntialias = true, SubpixelText = true, TextAlign = align,
            Typeface = SKTypeface.FromFamilyName(family, bold ? SKFontStyle.Bold : SKFontStyle.Normal),
        };
        while (paint.MeasureText(text) > maxWidth && paint.TextSize > 10)
        {
            paint.TextSize -= 1;
        }

        if (shadow)
        {
            using var shade = paint.Clone();
            shade.Color = new SKColor(0, 0, 0, 60);
            canvas.DrawText(text, x + 1.5f, baseline + 1.5f, shade);
        }

        canvas.DrawText(text, x, baseline, paint);
    }
}
