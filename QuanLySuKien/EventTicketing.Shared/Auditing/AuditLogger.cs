using System.Text.Json;
using Dapper;
using EventTicketing.Shared.Data;
using EventTicketing.Shared.Security;
using Microsoft.Extensions.Logging;

namespace EventTicketing.Shared.Auditing;

public sealed class AuditLogger : IAuditLogger
{
    private static readonly HashSet<string> ValidSchemas =
        new(StringComparer.OrdinalIgnoreCase) { "auth", "catalog", "booking", "payments", "ticketing" };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _table;
    private readonly IDbConnectionFactory _db;
    private readonly ICurrentUser _user;
    private readonly ILogger<AuditLogger> _logger;

    public AuditLogger(string schema, IDbConnectionFactory db, ICurrentUser user, ILogger<AuditLogger> logger)
    {
        if (!ValidSchemas.Contains(schema))
            throw new ArgumentException($"Schema không hợp lệ: {schema}", nameof(schema));

        _table = $"{schema}.audit_logs";
        _db = db;
        _user = user;
        _logger = logger;
    }

    public async Task LogAsync(string action, string entity, object? entityId = null,
        object? oldValue = null, object? newValue = null, long? actorId = null,
        CancellationToken ct = default)
    {
        try
        {
            var sql = $@"INSERT INTO {_table} (actor_id, action, entity, entity_id, old_value, new_value, ip_address)
                         VALUES (@ActorId, @Action, @Entity, @EntityId, @OldValue, @NewValue, @Ip)";

            await using var conn = await _db.OpenAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition(sql, new
            {
                ActorId = actorId ?? _user.UserId,
                Action = action,
                Entity = entity,
                EntityId = entityId?.ToString(),
                OldValue = oldValue is null ? null : JsonSerializer.Serialize(oldValue, Json),
                NewValue = newValue is null ? null : JsonSerializer.Serialize(newValue, Json),
                Ip = _user.IpAddress
            }, cancellationToken: ct));
        }
        catch (Exception ex)
        {
            // Ghi nhật ký lỗi không được làm hỏng thao tác chính của người dùng.
            _logger.LogError(ex, "Không ghi được audit log {Action} {Entity}", action, entity);
        }
    }
}
