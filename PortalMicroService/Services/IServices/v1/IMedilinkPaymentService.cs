using ApiResponse = Common.DTOs.Response.Api;
using DTORequest = PortalMicroService.DTOs.Request.v1;
using DTOResponse = PortalMicroService.DTOs.Response.v1;

namespace PortalMicroService.Services.IService.v1
{
    public interface IMedilinkPaymentService
    {
        Task<ApiResponse.Response<DTOResponse.MedilinkTransferResponse>> CreateTransferRequestAsync(DTORequest.MedilinkTransferRequest request);
        Task<ApiResponse.Response<DTOResponse.MedilinkTransferStatusResponse>> GetTransferStatusAsync(string referenceNo);
        Task<ApiResponse.Response<List<DTOResponse.MedilinkReconTransactionResponse>>> GetDailyReconAsync(DateTime date, string? paymentMode = null, string? status = null);
        Task<ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>> ApproveTransferAsync(DTORequest.MedilinkApprovalRequest request);
        Task<ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>> CancelTransferAsync(DTORequest.MedilinkApprovalRequest request);
    }
}