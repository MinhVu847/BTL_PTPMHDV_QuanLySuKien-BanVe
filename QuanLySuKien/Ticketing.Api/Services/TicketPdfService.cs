using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Ticketing.Api.Models;

namespace Ticketing.Api.Services;

/// <summary>Vẽ ảnh QR và file PDF của vé.</summary>
public static class TicketPdfService
{
    public static byte[] QrPng(string token)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(token, QRCodeGenerator.ECCLevel.Q);
        return new PngByteQRCode(data).GetGraphic(10);
    }

    public static string QrDataUri(string token) => "data:image/png;base64," + Convert.ToBase64String(QrPng(token));

    public static string FormatMoney(decimal v) =>
        v <= 0 ? "Miễn phí" : v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.') + " đ";

    public static byte[] BuildPdf(TicketDto t, EventInfo ev, string? ticketTypeName)
    {
        var qr = QrPng(t.QrToken);

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A5.Landscape());
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(11));

                page.Header().Text("VÉ THAM DỰ SỰ KIỆN").Bold().FontSize(12).FontColor(Colors.Grey.Darken1);

                page.Content().PaddingVertical(8).Row(row =>
                {
                    row.RelativeItem().Column(col =>
                    {
                        col.Spacing(5);
                        col.Item().Text(ev.Title).Bold().FontSize(20);
                        col.Item().Text($"Thời gian: {ev.StartTime:HH:mm dd/MM/yyyy}");
                        col.Item().Text($"Địa điểm: {ev.VenueName}" + (string.IsNullOrWhiteSpace(ev.VenueAddress) ? "" : $", {ev.VenueAddress}"));
                        col.Item().PaddingTop(6).Text($"Người giữ vé: {t.HolderName}").Bold();
                        col.Item().Text($"Loại vé: {ticketTypeName ?? ("#" + t.TicketTypeId)}   |   Giá: {FormatMoney(t.Price)}");
                        col.Item().Text($"Mã vé: #{t.Id}   |   Đơn hàng: #{t.OrderId}");
                        if (t.Status != "VALID")
                            col.Item().PaddingTop(4).Text($"Trạng thái: {t.Status}").Bold().FontColor(Colors.Red.Medium);
                    });

                    row.ConstantItem(150).Column(col =>
                    {
                        col.Item().Image(qr);
                        col.Item().AlignCenter().Text("Quét mã tại cửa").FontSize(9).FontColor(Colors.Grey.Darken1);
                    });
                });

                page.Footer().Text("Mỗi mã QR chỉ dùng được một lần. Vui lòng không chia sẻ mã này.")
                    .FontSize(8).FontColor(Colors.Grey.Medium);
            });
        }).GeneratePdf();
    }
}
