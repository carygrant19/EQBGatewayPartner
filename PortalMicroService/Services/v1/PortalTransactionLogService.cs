using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PortalMicroService.Data;
using PortalMicroService.Models.v1;
using PortalMicroService.Services.IService.v1;

namespace PortalMicroService.Services.v1
{
    public class PortalTransactionLogService(
        IServiceScopeFactory scopeFactory,
        ILogger<PortalTransactionLogService> logger) : IPortalTransactionLogService
    {
        private readonly IServiceScopeFactory _scopeFactory = scopeFactory;
        private readonly ILogger<PortalTransactionLogService> _logger = logger;

        public async Task<long> LogRequestAsync(
            string module,
            string uniqueIdentifier,
            string referenceNo,
            string url,
            string requestBody,
            string? requestHeader,
            DateTime requestDate)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();

                var log = new PortalTransactionLog
                {
                    Module = module,
                    UniqueIdentifier = uniqueIdentifier,
                    ReferenceNo = referenceNo,
                    Url = url,
                    Request = requestBody ?? string.Empty,
                    RequestHeader = requestHeader,
                    RequestDate = requestDate
                };

                db.TransactionLogs.Add(log);
                await db.SaveChangesAsync();
                return log.Id;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to insert Portal transaction_log | Ref: {Ref} | UID: {UID}", referenceNo, uniqueIdentifier);
                return 0;
            }
        }

        public async Task LogResponseAsync(
            long logId,
            string? responseBody,
            string? responseCode,
            DateTime responseDate,
            string? referenceNo = null)
        {
            if (logId <= 0) return;

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PortalDbContext>();

                await db.TransactionLogs
                    .Where(l => l.Id == logId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(l => l.ReferenceNo, l => string.IsNullOrWhiteSpace(referenceNo) ? l.ReferenceNo : referenceNo)
                        .SetProperty(l => l.Response, responseBody)
                        .SetProperty(l => l.ResponseCode, responseCode)
                        .SetProperty(l => l.ResponseDate, responseDate));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update Portal transaction_log | LogId: {LogId}", logId);
            }
        }
    }
}