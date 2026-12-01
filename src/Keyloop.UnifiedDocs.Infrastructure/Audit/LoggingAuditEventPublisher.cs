using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Domain.Events;
using Microsoft.Extensions.Logging;

namespace Keyloop.UnifiedDocs.Infrastructure.Audit;

public sealed class LoggingAuditEventPublisher : IAuditEventPublisher
{
    private readonly ILogger<LoggingAuditEventPublisher> _logger;

    public LoggingAuditEventPublisher(ILogger<LoggingAuditEventPublisher> logger)
    {
        _logger = logger;
    }

    public Task PublishAsync(
        DocumentLookupCompletedEvent auditEvent,
        CancellationToken cancellationToken)
    {
        try
        {
            _logger.LogInformation(
                "Document lookup completed. TenantId: {TenantId}, Vin: {Vin}, CorrelationId: {CorrelationId}, PartialFailure: {PartialFailure}, DocumentCount: {DocumentCount}, OccurredAtUtc: {OccurredAtUtc}",
                auditEvent.TenantId.Value,
                auditEvent.Vin.Value,
                auditEvent.CorrelationId,
                auditEvent.PartialFailure,
                auditEvent.DocumentCount,
                auditEvent.OccurredAtUtc);
        }
        catch (Exception exception)
        {
            try
            {
                _logger.LogError(exception, "Failed to write document lookup audit event.");
            }
            catch (Exception)
            {
            }
        }

        return Task.CompletedTask;
    }
}
