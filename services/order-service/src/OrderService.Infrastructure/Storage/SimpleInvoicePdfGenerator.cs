using System.Globalization;
using System.Text;
using OrderService.Application.Abstractions;

namespace OrderService.Infrastructure.Storage;

/// <summary>
/// Deterministic, zero-native-dependency PDF 1.4 single-page invoice generator.
/// </summary>
public sealed class SimpleInvoicePdfGenerator : IInvoicePdfGenerator
{
    public byte[] Generate(InvoiceDocumentData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var utc = data.GeneratedAtUtc.Kind == DateTimeKind.Utc
            ? data.GeneratedAtUtc
            : DateTime.SpecifyKind(data.GeneratedAtUtc, DateTimeKind.Utc);

        var contentBuilder = new StringBuilder(512);
        contentBuilder.Append("BT\n");
        contentBuilder.Append("/F1 16 Tf\n");
        contentBuilder.Append("50 740 Td\n");
        contentBuilder.Append("(MINI-KUBERNETES ORDER INVOICE) Tj\n");
        contentBuilder.Append("/F1 11 Tf\n");
        AppendTextLine(contentBuilder, 0, -28, $"Order Code: {data.OrderCode}");
        AppendTextLine(contentBuilder, 0, -18, $"Customer ID: {data.CustomerId}");
        AppendTextLine(contentBuilder, 0, -18, $"SKU: {data.Sku}");
        AppendTextLine(contentBuilder, 0, -18, $"Quantity: {data.Quantity.ToString(CultureInfo.InvariantCulture)}");
        AppendTextLine(contentBuilder, 0, -18, $"Unit Price: {data.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture)}");
        AppendTextLine(contentBuilder, 0, -18, $"Total Amount: {data.TotalAmount.ToString("0.00", CultureInfo.InvariantCulture)}");
        AppendTextLine(contentBuilder, 0, -18, $"Status: {data.Status.ToString().ToUpperInvariant()}");
        AppendTextLine(contentBuilder, 0, -18, $"Invoice Version: v{data.Version.ToString(CultureInfo.InvariantCulture)}");
        AppendTextLine(contentBuilder, 0, -18, $"Generated At (UTC): {utc.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture)}");
        contentBuilder.Append("ET\n");

        var contentBytes = Encoding.Latin1.GetBytes(contentBuilder.ToString());

        using var stream = new MemoryStream(2048);
        using var writer = new StreamWriter(stream, Encoding.Latin1, bufferSize: 1024, leaveOpen: true)
        {
            NewLine = "\n"
        };

        writer.Write("%PDF-1.4\n");
        writer.Flush();

        var offsets = new long[6];

        offsets[1] = stream.Position;
        writer.Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        writer.Flush();

        offsets[2] = stream.Position;
        writer.Write("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        writer.Flush();

        offsets[3] = stream.Position;
        writer.Write("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n");
        writer.Flush();

        offsets[4] = stream.Position;
        writer.Write($"4 0 obj\n<< /Length {contentBytes.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
        writer.Flush();
        stream.Write(contentBytes, 0, contentBytes.Length);
        writer.Write("endstream\nendobj\n");
        writer.Flush();

        offsets[5] = stream.Position;
        writer.Write("5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");
        writer.Flush();

        var xrefOffset = stream.Position;
        writer.Write("xref\n0 6\n0000000000 65535 f \n");
        for (var i = 1; i <= 5; i++)
        {
            writer.Write(string.Create(CultureInfo.InvariantCulture, $"{offsets[i]:D10} 00000 n \n"));
        }

        writer.Write(string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n"));
        writer.Flush();

        return stream.ToArray();
    }

    private static void AppendTextLine(StringBuilder sb, int dx, int dy, string text)
    {
        sb.Append(CultureInfo.InvariantCulture, $"{dx} {dy} Td\n");
        sb.Append('(');
        AppendEscapedPdfString(sb, text);
        sb.Append(") Tj\n");
    }

    private static void AppendEscapedPdfString(StringBuilder sb, string text)
    {
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '(':
                    sb.Append("\\(");
                    break;
                case ')':
                    sb.Append("\\)");
                    break;
                case >= ' ' and <= '~':
                    sb.Append(ch);
                    break;
                default:
                    sb.Append('?');
                    break;
            }
        }
    }
}
