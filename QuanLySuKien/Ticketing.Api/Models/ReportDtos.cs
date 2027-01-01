namespace Ticketing.Api.Models;

public class ReportTotals
{
    public int EventCount { get; set; }
    /// <summary>Vé bán ra còn hiệu lực (VALID + USED).</summary>
    public int Sold { get; set; }
    public int Cancelled { get; set; }
    public int CheckedIn { get; set; }
    public decimal Revenue { get; set; }
    /// <summary>Số vé đã check-in chia số vé bán ra (0 đến 1).</summary>
    public double AttendanceRate { get; set; }
}

public class TopEventRow
{
    public long EventId { get; set; }
    public string Title { get; set; } = "";
    public int Sold { get; set; }
    public int CheckedIn { get; set; }
    public decimal Revenue { get; set; }
}

public class DayRow
{
    /// <summary>Ngày dạng yyyy-MM-dd.</summary>
    public string Day { get; set; } = "";
    public int Sold { get; set; }
    public decimal Revenue { get; set; }
}

public class DashboardReport
{
    public string Scope { get; set; } = "";
    public string? From { get; set; }
    public string? To { get; set; }
    public ReportTotals Totals { get; set; } = new();
    public List<TopEventRow> TopEvents { get; set; } = new();
    public List<DayRow> ByDay { get; set; } = new();
    public DateTime GeneratedAt { get; set; }
}

public class TicketTypeRow
{
    public long TicketTypeId { get; set; }
    public string? Name { get; set; }
    public int? QuantityTotal { get; set; }
    public int Sold { get; set; }
    public int Cancelled { get; set; }
    public int CheckedIn { get; set; }
    public decimal Revenue { get; set; }
}

public class CheckInResultRow
{
    public string Result { get; set; } = "";
    public int Count { get; set; }
}

public class EventReport
{
    public EventInfo Event { get; set; } = new();
    public ReportTotals Totals { get; set; } = new();
    /// <summary>Vé bán ra chia tổng số vé phát hành (null nếu không lấy được từ Catalog).</summary>
    public double? FillRate { get; set; }
    public List<TicketTypeRow> ByTicketType { get; set; } = new();
    public List<CheckInResultRow> CheckInResults { get; set; } = new();
    public DateTime GeneratedAt { get; set; }
}

public class TicketTypeInfo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int QuantityTotal { get; set; }
    public decimal Price { get; set; }
}
