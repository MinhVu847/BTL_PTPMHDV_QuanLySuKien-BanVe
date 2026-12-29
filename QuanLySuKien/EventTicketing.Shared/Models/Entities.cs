namespace EventTicketing.Shared.Models;

/// <summary>Bảng có cột audit: ai tạo, ai sửa, lúc nào.</summary>
public abstract class AuditableEntity
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
}

/// <summary>Bảng có thêm xoá mềm (users, venues, events, ticket_types).</summary>
public abstract class SoftDeletableEntity : AuditableEntity
{
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public long? DeletedBy { get; set; }
}
