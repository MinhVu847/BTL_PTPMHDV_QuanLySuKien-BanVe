using Catalog.Api.Models;
using EventTicketing.Shared.Data;

namespace Catalog.Api.Repositories;

public class ImportExportRepository : BaseRepository
{
    private const int MaxExportRows = 10000;

    public ImportExportRepository(IDbConnectionFactory db) : base(db) { }

    public Task<long> InsertJobAsync(string type, string target, string? fileName, long userId, CancellationToken ct = default) =>
        ExecuteScalarAsync<long>(
            @"INSERT INTO catalog.import_export_jobs (job_type, target, status, file_name, requested_by)
              OUTPUT INSERTED.id VALUES (@Type, @Target, N'RUNNING', @FileName, @UserId)",
            new { Type = type, Target = target, FileName = fileName, UserId = userId }, ct)!;

    public Task<int> FinishJobAsync(long id, string status, string? message, CancellationToken ct = default) =>
        ExecuteAsync(
            @"UPDATE catalog.import_export_jobs SET status = @Status, message = @Message, finished_at = SYSUTCDATETIME() WHERE id = @Id",
            new { Id = id, Status = status, Message = message is { Length: > 500 } ? message[..500] : message }, ct);

    public Task<JobDto?> GetJobAsync(long id, CancellationToken ct = default) =>
        QueryFirstOrDefaultAsync<JobDto>(
            @"SELECT id, job_type, target, status, file_name, requested_by, message, finished_at, created_at
              FROM catalog.import_export_jobs WHERE id = @Id", new { Id = id }, ct);

    public async Task<List<ExportEventRow>> ExportEventsAsync(long? managerId, CancellationToken ct = default) =>
        (await QueryAsync<ExportEventRow>(
            $@"SELECT TOP ({MaxExportRows}) e.id, e.venue_id, v.name AS venue_name, e.manager_id, e.title, e.description,
                      e.start_time, e.end_time, e.status, e.banner_url
               FROM catalog.events e JOIN catalog.venues v ON v.id = e.venue_id
               WHERE e.is_deleted = 0 AND (@ManagerId IS NULL OR e.manager_id = @ManagerId)
               ORDER BY e.id", new { ManagerId = managerId }, ct)).ToList();

    public async Task<List<ExportTicketTypeRow>> ExportTicketTypesAsync(long? managerId, long? eventId, CancellationToken ct = default) =>
        (await QueryAsync<ExportTicketTypeRow>(
            $@"SELECT TOP ({MaxExportRows}) tt.id, tt.event_id, e.title AS event_title, tt.name, tt.price, tt.quantity_total,
                      tt.sale_start, tt.sale_end, tt.version
               FROM catalog.ticket_types tt JOIN catalog.events e ON e.id = tt.event_id
               WHERE tt.is_deleted = 0 AND e.is_deleted = 0
                 AND (@ManagerId IS NULL OR e.manager_id = @ManagerId)
                 AND (@EventId IS NULL OR tt.event_id = @EventId)
               ORDER BY tt.id", new { ManagerId = managerId, EventId = eventId }, ct)).ToList();
}
