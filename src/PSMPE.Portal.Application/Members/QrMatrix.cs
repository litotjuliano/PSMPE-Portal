using QRCoder;

namespace PSMPE.Portal.Application.Members;

/// <summary>Encodes text as a QR code and returns just the module grid (true = dark), without the quiet zone,
/// so the ID card can choose its own whitespace.</summary>
internal static class QrMatrix
{
    private const int QuietZone = 4; // QRCoder's ModuleMatrix includes 4 modules of quiet zone on every side.

    public static bool[][] Encode(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        var size = matrix.Count - 2 * QuietZone;
        var grid = new bool[size][];
        for (var row = 0; row < size; row++)
        {
            grid[row] = new bool[size];
            for (var col = 0; col < size; col++)
            {
                grid[row][col] = matrix[row + QuietZone][col + QuietZone];
            }
        }

        return grid;
    }
}
