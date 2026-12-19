using SkiaSharp;

namespace PSMPE.Portal.Application.Members;

/// <summary>Everything printed on a membership ID card, already worded (see MembershipDocumentRules).</summary>
/// <param name="AddressLines">At most two lines are drawn.</param>
/// <param name="Photo">The member's photo (any image format SkiaSharp reads); null or unreadable draws the placeholder.</param>
public record IdCardData(
    string LastName, string FirstName, string? MiddleName, string[] AddressLines,
    string IdNumber, string MemberSince, string ValidUntil, string ClassLabel, byte[]? Photo);

/// <summary>
/// Renders the membership ID card: a 1011x638 px JPEG (CR80, 85.6x54 mm at 300 dpi). The layout follows the
/// owner's reference card (PSMP Membershiip Card.png, 1586x992): most drawing is done in that reference's
/// coordinate space and scaled down, while the QR code and barcode are placed in whole device pixels so
/// they stay crisp and scannable. The QR code and the Code 128 barcode both carry the membership ID.
/// A future redesign replaces this file only. Like ReceiptGenerator it is a pure renderer; on Linux it needs
/// fontconfig and Liberation fonts (Arial / Arial Narrow stand-ins) - see the WebAPI Dockerfile.
/// </summary>
public static class MembershipIdCardGenerator
{
    private const int Width = 1011;
    private const int Height = 638;
    private const float RefW = 1586;
    private const float RefH = 992;

    private static readonly SKColor Red = new(0xC4, 0x16, 0x1C);
    private static readonly SKColor Blue = new(0x1F, 0x3F, 0xC8);
    private static readonly SKColor LabelBlue = new(0x1B, 0x3A, 0xA8);
    private static readonly SKColor Ink = new(0x22, 0x22, 0x22);
    private static readonly SKColor DateRed = new(0xC8, 0x16, 0x1E);

    private static float X(float reference) => reference * Width / RefW;
    private static float Y(float reference) => reference * Height / RefH;

    /// <exception cref="ArgumentException">The ID number cannot be encoded as a Code 128-B barcode.</exception>
    public static byte[] Generate(IdCardData data)
    {
        // Encode first so an unprintable ID fails before any drawing work.
        var bars = Code128.Encode(data.IdNumber);
        var qr = QrMatrix.Encode(data.IdNumber);

        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);

        canvas.Save();
        canvas.Scale(Width / RefW, Height / RefH);
        DrawBackground(canvas);
        DrawHeader(canvas);
        DrawPhoto(canvas, data.Photo);
        DrawFields(canvas, data);
        DrawBand(canvas, data.ClassLabel);
        canvas.Restore();

        // Device pixels from here: whole-pixel modules keep the codes sharp.
        DrawQr(canvas, qr);
        DrawBarcode(canvas, bars);
        canvas.Scale(Width / RefW, Height / RefH);
        Text(canvas, "www.psmpe.com", RefW / 2, 970, 500, Ink, 31, align: SKTextAlign.Center);

        using var image = SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        return jpeg.ToArray();
    }

    private static void DrawBackground(SKCanvas canvas)
    {
        using (var wash = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 260), new SKPoint(0, 720), new SKColor[] { SKColors.White, new SKColor(0xE6, 0xEE, 0xFA) }, null, SKShaderTileMode.Clamp),
        })
        {
            canvas.DrawRect(0, 0, RefW, RefH, wash);
        }

        // Soft blue / green / red glows echoing the logo's three colours, as on the reference.
        Glow(canvas, 1060, 470, 380, new SKColor(0x8C, 0xA6, 0xEE, 90));
        Glow(canvas, 850, 440, 230, new SKColor(0x3C, 0xDC, 0x50, 55));
        Glow(canvas, 1230, 560, 230, new SKColor(0xF0, 0x40, 0x40, 50));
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
            canvas.DrawCircle(165, 135, 124, rim);
            canvas.Save();
            using (var clip = new SKPath())
            {
                clip.AddCircle(165, 135, 120);
                canvas.ClipPath(clip, SKClipOperation.Intersect, true);
            }

            var h = 240f * logo.Height / logo.Width;
            canvas.DrawBitmap(logo, new SKRect(45, 135 - h / 2, 285, 135 + h / 2), smooth);
            canvas.Restore();
        }

        Text(canvas, "PHILIPPINES SOCIETY OF MASTER PLUMBERS", 940, 76, 1190, Red, 66, "Arial Narrow", align: SKTextAlign.Center, shadow: true);
        Text(canvas, "AND PLUMBING ENGINEERS (PSMPE), INC.", 948, 138, 1190, Red, 66, "Arial Narrow", align: SKTextAlign.Center, shadow: true);
        Text(canvas, "ACCREDITED PROFESSIONAL ORGANIZATION (APO) FOR MASTER PLUMBERS", 941, 177, 1180, Blue, 33, "Arial Narrow", align: SKTextAlign.Center);
        Text(canvas, "4/F RCDC Bldg., 154 Roosevelt Ave., Cor., SFDM, Quezon City", 912, 212, 1000, Ink, 31, bold: false, align: SKTextAlign.Center);

        Text(canvas, "(02) 8526-4833", 515, 245, 260, Ink, 31, bold: false);
        Text(canvas, "pspe_secretariat@yahoo.com.ph", 862, 245, 520, Ink, 31, bold: false);
        DrawPhoneIcon(canvas);
        DrawMailIcon(canvas);

        using var rule = new SKPaint { Color = new SKColor(0x2F, 0x6F, 0xD0), StrokeWidth = 2, IsAntialias = true };
        canvas.DrawLine(45, 265, 1543, 265, rule);
    }

    private static void DrawPhoneIcon(SKCanvas canvas)
    {
        using var stroke = new SKPaint
        {
            Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 8, StrokeCap = SKStrokeCap.Round, IsAntialias = true,
        };
        using var handset = new SKPath();
        handset.MoveTo(484, 226);
        handset.CubicTo(481, 240, 490, 250, 504, 247);
        canvas.DrawPath(handset, stroke);
    }

    private static void DrawMailIcon(SKCanvas canvas)
    {
        using var stroke = new SKPaint
        {
            Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 3, StrokeJoin = SKStrokeJoin.Round, IsAntialias = true,
        };
        canvas.DrawRect(813, 228, 33, 20, stroke);
        using var flap = new SKPath();
        flap.MoveTo(813, 229);
        flap.LineTo(829.5f, 243);
        flap.LineTo(846, 229);
        canvas.DrawPath(flap, stroke);
    }

    private static void DrawPhoto(SKCanvas canvas, byte[]? photoBytes)
    {
        using (var frame = new SKPaint { Color = new SKColor(0x2F, 0x6F, 0xD0), IsAntialias = true })
        {
            canvas.DrawRect(45, 288, 337, 409, frame);
        }

        var inner = new SKRect(50, 293, 377, 692);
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

    /// <summary>The reference card's blue head-and-shoulders silhouette on a light blue field.</summary>
    private static void DrawPlaceholder(SKCanvas canvas, SKRect area)
    {
        using var field = new SKPaint { Color = new SKColor(0xA6, 0xD4, 0xFA) };
        canvas.DrawRect(area, field);

        using var figure = new SKPaint { Color = new SKColor(0x2D, 0x6F, 0xCB), IsAntialias = true };
        canvas.DrawCircle(218, 442, 74, figure);
        using var shoulders = new SKPath();
        shoulders.MoveTo(75, 655);
        shoulders.CubicTo(75, 590, 120, 540, 218, 538);
        shoulders.CubicTo(310, 540, 350, 590, 350, 655);
        shoulders.Close();
        canvas.DrawPath(shoulders, figure);
    }

    private static void DrawFields(SKCanvas canvas, IdCardData data)
    {
        // Values stop short of the QR code at the right (reference x 1344).
        Row(canvas, "LAST NAME", data.LastName.ToUpperInvariant(), 328);
        Row(canvas, "FIRST NAME", data.FirstName.ToUpperInvariant(), 388);
        Row(canvas, "MIDDLE NAME", (data.MiddleName ?? string.Empty).ToUpperInvariant(), 450);

        Label(canvas, "ADDRESS", 514);
        for (var i = 0; i < Math.Min(2, data.AddressLines.Length); i++)
        {
            Text(canvas, data.AddressLines[i].ToUpperInvariant(), 792, 512 + i * 43, 650, SKColors.Black, 42);
        }

        Footer(canvas, "ID NUMBER", data.IdNumber, 551, SKColors.Black);
        Footer(canvas, "MEMBER SINCE", data.MemberSince, 905, SKColors.Black);
        Footer(canvas, "VALID UNTIL", data.ValidUntil, 1315, DateRed);
    }

    private static void Row(SKCanvas canvas, string label, string value, float baseline)
    {
        Label(canvas, label, baseline);
        Text(canvas, value, 792, baseline + 7, 530, SKColors.Black, 58);
    }

    private static void Label(SKCanvas canvas, string label, float baseline)
    {
        Text(canvas, label, 433, baseline, 290, LabelBlue, 35);

        using var arrow = new SKPaint { Color = new SKColor(0x2B, 0x6C, 0xD8), IsAntialias = true };
        using var triangle = new SKPath();
        triangle.MoveTo(737, baseline - 25);
        triangle.LineTo(737, baseline - 1);
        triangle.LineTo(757, baseline - 13);
        triangle.Close();
        canvas.DrawPath(triangle, arrow);
    }

    private static void Footer(SKCanvas canvas, string label, string value, float centerX, SKColor valueColor)
    {
        Text(canvas, label, centerX, 620, 380, LabelBlue, 33, align: SKTextAlign.Center);
        Text(canvas, value, centerX, 682, 360, valueColor, 58, align: SKTextAlign.Center);
    }

    private static void DrawBand(SKCanvas canvas, string classLabel)
    {
        using (var band = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(RefW, 0),
                new SKColor[] { new SKColor(0x0A, 0x3A, 0x9A), new SKColor(0x1A, 0x55, 0xC2), new SKColor(0x0A, 0x3A, 0x9A) },
                null, SKShaderTileMode.Clamp),
        })
        using (var gold = new SKPaint { Color = new SKColor(0xF0, 0xB3, 0x23) })
        {
            canvas.DrawRect(0, 721, RefW, 100, band);
            canvas.DrawRect(0, 714, RefW, 7, gold);
            canvas.DrawRect(0, 821, RefW, 7, gold);
        }

        Text(canvas, classLabel.ToUpperInvariant(), RefW / 2, 805, 1480, SKColors.White, 100, align: SKTextAlign.Center);
    }

    /// <summary>QR code of the membership ID in the free corner beside the name block, on a white panel.
    /// Whole-pixel modules, a 2-module quiet margin on the panel (the pale card around it adds the rest).</summary>
    private static void DrawQr(SKCanvas canvas, bool[][] qr)
    {
        var n = qr.Length;
        var right = X(1540);
        var top = Y(280);
        var room = (int)Math.Min(Y(476) - top, 130);
        var module = Math.Max(2, room / (n + 4));
        var panel = (n + 4) * module;
        var left = right - panel;

        using var white = new SKPaint { Color = SKColors.White };
        using var edge = new SKPaint { Color = new SKColor(0xC9, 0xD3, 0xE6), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        canvas.DrawRect(left, top, panel, panel, white);
        canvas.DrawRect(left + 0.5f, top + 0.5f, panel - 1, panel - 1, edge);

        using var black = new SKPaint { Color = SKColors.Black };
        for (var row = 0; row < n; row++)
        {
            for (var col = 0; col < n; col++)
            {
                if (qr[row][col])
                {
                    canvas.DrawRect(left + (col + 2) * module, top + (row + 2) * module, module, module, black);
                }
            }
        }
    }

    private static void DrawBarcode(SKCanvas canvas, string bars)
    {
        // Integer module width so bars stay crisp; centred, with the quiet zone this leaves either side.
        var modules = bars.Sum(c => c - '0');
        var moduleWidth = Math.Max(1, 930 / modules);
        var x = (Width - modules * moduleWidth) / 2f;
        var top = (float)Math.Round(Y(842));
        var height = (float)Math.Round(Y(935)) - top;
        using var black = new SKPaint { Color = SKColors.Black };
        var isBar = true;
        foreach (var c in bars)
        {
            var w = (c - '0') * moduleWidth;
            if (isBar)
            {
                canvas.DrawRect(x, top, w, height, black);
            }

            x += w;
            isBar = !isBar;
        }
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
            canvas.DrawText(text, x + 2, baseline + 2, shade);
        }

        canvas.DrawText(text, x, baseline, paint);
    }
}
