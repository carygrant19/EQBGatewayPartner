namespace PortalMicroService.Services.IService.v1
{
    public interface IPortalTransactionLogService
    {
        Task<long> LogRequestAsync(
            string module,
            string uniqueIdentifier,
            string referenceNo,
            string url,
            string requestBody,
            string? requestHeader,
            DateTime requestDate);

        Task LogResponseAsync(
            long logId,
            string? responseBody,
            string? responseCode,
            DateTime responseDate,
            string? referenceNo = null);
    }
}