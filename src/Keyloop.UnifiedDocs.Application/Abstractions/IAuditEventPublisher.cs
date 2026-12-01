using Keyloop.UnifiedDocs.Domain.Events;

namespace Keyloop.UnifiedDocs.Application.Abstractions;

public interface IAuditEventPublisher
{
    Task PublishAsync(
        DocumentLookupCompletedEvent auditEvent,
        CancellationToken cancellationToken);
}
