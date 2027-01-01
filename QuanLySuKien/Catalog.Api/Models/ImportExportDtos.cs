namespace Catalog.Api.Models;

public class JobDto
{
    public long Id { get; set; }
    public string JobType { get; set; } = "";
    public string Target { get; set; } = "";
    public string Status { get; set; } = "";
    public string? FileName { get; set; }
    public long RequestedBy { get; set; }
    public string? Message { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ImportRowError
{
    public int Row { get; set; }
    public string Message { get; set; } = "";
}

public class ImportResult
{
    public long JobId { get; set; }
    public string Status { get; set; } = "";
    public int Total { get; set; }
    public int Succeeded { get; set; }
    public int Failed { get; set; }
    /// <summary>Tối đa 50 lỗi đầu tiên, mỗi lỗi kèm số dòng trong file (dòng 1 là tiêu đề).</summary>
    public List<ImportRowError> Errors { get; set; } = new();
}

public class ExportEventRow
{
    public long Id { get; set; }
    public long VenueId { get; set; }
    public string VenueName { get; set; } = "";
    public long ManagerId { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string Status { get; set; } = "";
    public string? BannerUrl { get; set; }
}

public class ExportTicketTypeRow
{
    public long Id { get; set; }
    public long EventId { get; set; }
    public string EventTitle { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int QuantityTotal { get; set; }
    public DateTime SaleStart { get; set; }
    public DateTime SaleEnd { get; set; }
    public int Version { get; set; }
}
