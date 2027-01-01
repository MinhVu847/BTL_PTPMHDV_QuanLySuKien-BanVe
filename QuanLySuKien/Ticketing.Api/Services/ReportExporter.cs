using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Ticketing.Api.Models;

namespace Ticketing.Api.Services;

/// <summary>Xuất báo cáo ra file Excel (.xlsx) hoặc PDF.</summary>
public static class ReportExporter
{
    public static string Vnd(decimal v) =>
        v.ToString("#,##0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.') + " đ";

    public static string Pct(double v) => (v * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";

    // ==================== Excel ====================
    public static byte[] DashboardXlsx(DashboardReport r)
    {
        using var wb = new XLWorkbook();

        var s = wb.AddWorksheet("Tổng quan");
        s.Cell(1, 1).Value = "Báo cáo tổng quan";
        s.Cell(2, 1).Value = $"Phạm vi: {(r.Scope == "ALL" ? "Toàn hệ thống" : "Sự kiện của tôi")}";
        s.Cell(3, 1).Value = $"Tạo lúc: {r.GeneratedAt:HH:mm dd/MM/yyyy} (UTC)";
        Header(s, 5, "Chỉ số", "Giá trị");
        Row(s, 6, "Số sự kiện có bán vé", r.Totals.EventCount);
        Row(s, 7, "Vé bán ra", r.Totals.Sold);
        Row(s, 8, "Vé đã huỷ", r.Totals.Cancelled);
        Row(s, 9, "Vé đã check-in", r.Totals.CheckedIn);
        Row(s, 10, "Tỉ lệ tham dự", Pct(r.Totals.AttendanceRate));
        Row(s, 11, "Doanh thu (đ)", (double)r.Totals.Revenue);
        s.Cell(1, 1).Style.Font.Bold = true;
        s.Columns().AdjustToContents();

        var top = wb.AddWorksheet("Top sự kiện");
        Header(top, 1, "Mã", "Sự kiện", "Vé bán", "Đã check-in", "Doanh thu (đ)");
        var i = 2;
        foreach (var e in r.TopEvents)
        {
            top.Cell(i, 1).Value = (double)e.EventId; top.Cell(i, 2).Value = e.Title;
            top.Cell(i, 3).Value = e.Sold; top.Cell(i, 4).Value = e.CheckedIn; top.Cell(i, 5).Value = (double)e.Revenue;
            i++;
        }
        top.Columns().AdjustToContents();

        var day = wb.AddWorksheet("Theo ngày");
        Header(day, 1, "Ngày", "Vé bán", "Doanh thu (đ)");
        i = 2;
        foreach (var d in r.ByDay)
        {
            day.Cell(i, 1).Value = d.Day; day.Cell(i, 2).Value = d.Sold; day.Cell(i, 3).Value = (double)d.Revenue;
            i++;
        }
        day.Columns().AdjustToContents();

        return Save(wb);
    }

    public static byte[] EventXlsx(EventReport r)
    {
        using var wb = new XLWorkbook();

        var s = wb.AddWorksheet("Tổng quan");
        s.Cell(1, 1).Value = r.Event.Title;
        s.Cell(1, 1).Style.Font.Bold = true;
        s.Cell(2, 1).Value = $"Bắt đầu: {r.Event.StartTime:HH:mm dd/MM/yyyy} | {r.Event.VenueName}";
        Header(s, 4, "Chỉ số", "Giá trị");
        Row(s, 5, "Vé bán ra", r.Totals.Sold);
        Row(s, 6, "Vé đã huỷ", r.Totals.Cancelled);
        Row(s, 7, "Vé đã check-in", r.Totals.CheckedIn);
        Row(s, 8, "Tỉ lệ tham dự", Pct(r.Totals.AttendanceRate));
        Row(s, 9, "Tỉ lệ lấp đầy", r.FillRate is null ? "Không rõ" : Pct(r.FillRate.Value));
        Row(s, 10, "Doanh thu (đ)", (double)r.Totals.Revenue);
        s.Columns().AdjustToContents();

        var t = wb.AddWorksheet("Theo loại vé");
        Header(t, 1, "Loại vé", "Tổng phát hành", "Vé bán", "Đã huỷ", "Đã check-in", "Doanh thu (đ)");
        var i = 2;
        foreach (var x in r.ByTicketType)
        {
            t.Cell(i, 1).Value = x.Name ?? $"#{x.TicketTypeId}";
            if (x.QuantityTotal is not null) t.Cell(i, 2).Value = x.QuantityTotal.Value;
            t.Cell(i, 3).Value = x.Sold; t.Cell(i, 4).Value = x.Cancelled; t.Cell(i, 5).Value = x.CheckedIn;
            t.Cell(i, 6).Value = (double)x.Revenue;
            i++;
        }
        t.Columns().AdjustToContents();

        var c = wb.AddWorksheet("Check-in");
        Header(c, 1, "Kết quả", "Số lần quét");
        i = 2;
        foreach (var x in r.CheckInResults) { c.Cell(i, 1).Value = x.Result; c.Cell(i, 2).Value = x.Count; i++; }
        c.Columns().AdjustToContents();

        return Save(wb);
    }

    // ==================== PDF ====================
    public static byte[] DashboardPdf(DashboardReport r) => Document.Create(doc => doc.Page(page =>
    {
        PageSetup(page, "BÁO CÁO TỔNG QUAN");
        page.Content().Column(col =>
        {
            col.Spacing(10);
            col.Item().Text($"Phạm vi: {(r.Scope == "ALL" ? "Toàn hệ thống" : "Sự kiện của tôi")}" +
                            (r.From is null ? "" : $" | Từ {r.From}") + (r.To is null ? "" : $" đến {r.To}"));
            col.Item().Element(c => Kpis(c, r.Totals));

            col.Item().PaddingTop(6).Text("Top sự kiện theo doanh thu").Bold().FontSize(13);
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(4); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(2); });
                HeaderCells(t, "Sự kiện", "Vé bán", "Check-in", "Doanh thu");
                foreach (var e in r.TopEvents)
                {
                    t.Cell().Element(Cell).Text(e.Title);
                    t.Cell().Element(Cell).Text(e.Sold.ToString());
                    t.Cell().Element(Cell).Text(e.CheckedIn.ToString());
                    t.Cell().Element(Cell).Text(Vnd(e.Revenue));
                }
            });

            col.Item().PaddingTop(6).Text("Vé bán theo ngày").Bold().FontSize(13);
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(); c.RelativeColumn(2); });
                HeaderCells(t, "Ngày", "Vé bán", "Doanh thu");
                foreach (var d in r.ByDay)
                {
                    t.Cell().Element(Cell).Text(d.Day);
                    t.Cell().Element(Cell).Text(d.Sold.ToString());
                    t.Cell().Element(Cell).Text(Vnd(d.Revenue));
                }
            });
        });
    })).GeneratePdf();

    public static byte[] EventPdf(EventReport r) => Document.Create(doc => doc.Page(page =>
    {
        PageSetup(page, "BÁO CÁO SỰ KIỆN");
        page.Content().Column(col =>
        {
            col.Spacing(10);
            col.Item().Text(r.Event.Title).Bold().FontSize(16);
            col.Item().Text($"Bắt đầu: {r.Event.StartTime:HH:mm dd/MM/yyyy} | {r.Event.VenueName}");
            col.Item().Element(c => Kpis(c, r.Totals));
            if (r.FillRate is not null) col.Item().Text($"Tỉ lệ lấp đầy: {Pct(r.FillRate.Value)}");

            col.Item().PaddingTop(6).Text("Theo loại vé").Bold().FontSize(13);
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(3); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(); c.RelativeColumn(2); });
                HeaderCells(t, "Loại vé", "Phát hành", "Bán", "Huỷ", "Check-in", "Doanh thu");
                foreach (var x in r.ByTicketType)
                {
                    t.Cell().Element(Cell).Text(x.Name ?? $"#{x.TicketTypeId}");
                    t.Cell().Element(Cell).Text(x.QuantityTotal?.ToString() ?? "-");
                    t.Cell().Element(Cell).Text(x.Sold.ToString());
                    t.Cell().Element(Cell).Text(x.Cancelled.ToString());
                    t.Cell().Element(Cell).Text(x.CheckedIn.ToString());
                    t.Cell().Element(Cell).Text(Vnd(x.Revenue));
                }
            });

            col.Item().PaddingTop(6).Text("Kết quả quét check-in").Bold().FontSize(13);
            foreach (var x in r.CheckInResults) col.Item().Text($"{x.Result}: {x.Count}");
        });
    })).GeneratePdf();

    // ==================== Nội bộ ====================
    private static void PageSetup(PageDescriptor page, string title)
    {
        page.Size(PageSizes.A4);
        page.Margin(30);
        page.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(10));
        page.Header().Text(title).Bold().FontSize(14).FontColor(Colors.Grey.Darken2);
        page.Footer().AlignRight().Text(x => { x.Span("Trang "); x.CurrentPageNumber(); });
    }

    private static void Kpis(IContainer c, ReportTotals t) => c.Row(row =>
    {
        void Box(string label, string value) => row.RelativeItem().Border(1).BorderColor(Colors.Grey.Lighten2).Padding(6).Column(k =>
        {
            k.Item().Text(label).FontSize(8).FontColor(Colors.Grey.Darken1);
            k.Item().Text(value).Bold().FontSize(12);
        });
        Box("Vé bán ra", t.Sold.ToString());
        Box("Đã huỷ", t.Cancelled.ToString());
        Box("Check-in", t.CheckedIn.ToString());
        Box("Tỉ lệ tham dự", Pct(t.AttendanceRate));
        Box("Doanh thu", Vnd(t.Revenue));
    });

    private static IContainer Cell(IContainer c) =>
        c.BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).PaddingRight(4);

    private static void HeaderCells(TableDescriptor t, params string[] names)
    {
        foreach (var n in names)
            t.Cell().BorderBottom(1).BorderColor(Colors.Grey.Darken1).PaddingVertical(4).Text(n).Bold();
    }

    private static void Header(IXLWorksheet ws, int row, params string[] names)
    {
        for (var i = 0; i < names.Length; i++) ws.Cell(row, i + 1).Value = names[i];
        ws.Row(row).Style.Font.Bold = true;
        ws.Row(row).Style.Fill.BackgroundColor = XLColor.LightGray;
    }

    private static void Row(IXLWorksheet ws, int row, string label, double value) { ws.Cell(row, 1).Value = label; ws.Cell(row, 2).Value = value; }
    private static void Row(IXLWorksheet ws, int row, string label, int value) { ws.Cell(row, 1).Value = label; ws.Cell(row, 2).Value = value; }
    private static void Row(IXLWorksheet ws, int row, string label, string value) { ws.Cell(row, 1).Value = label; ws.Cell(row, 2).Value = value; }

    private static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
