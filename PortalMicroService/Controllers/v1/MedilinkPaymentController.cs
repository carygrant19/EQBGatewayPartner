using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortalMicroService.Services.IService.v1;
using System.Globalization;
using ApiResponse = Common.DTOs.Response.Api;
using DTORequest = PortalMicroService.DTOs.Request.v1;

namespace PortalMicroService.Controllers.v1
{
    //[Authorize]
    [ApiController]
    [Route("api/v1/ps")]
    public class MedilinkPaymentController(IMedilinkPaymentService medilinkPaymentService) : ControllerBase
    {
        private readonly IMedilinkPaymentService _medilinkPaymentService = medilinkPaymentService;

        [HttpPost("transfer")]
        public async Task<IActionResult> CreateTransferRequest([FromBody] DTORequest.MedilinkTransferRequest request)
        {
            if (request is null)
            {
                return BadRequest(new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "Request payload is required."
                });
            }

            try
            {
                var result = await _medilinkPaymentService.CreateTransferRequestAsync(request);
                return result.Success ? Ok(result) : BadRequest(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "An unexpected error occurred while saving the transfer request.",
                    Errors = [new ApiResponse.Error { Code = "500", Message = ex.Message }]
                });
            }
        }

        [HttpGet("status")]
        public async Task<IActionResult> GetTransferStatus([FromQuery] string referenceNo)
        {
            if (string.IsNullOrWhiteSpace(referenceNo))
            {
                return BadRequest(new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "ReferenceNo is required."
                });
            }

            try
            {
                var result = await _medilinkPaymentService.GetTransferStatusAsync(referenceNo);
                return result.Success ? Ok(result) : NotFound(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "An unexpected error occurred while retrieving transaction status.",
                    Errors = [new ApiResponse.Error { Code = "500", Message = ex.Message }]
                });
            }
        }

        [HttpGet("transactions")]
        public async Task<IActionResult> GetDailyRecon(
            [FromQuery] string? date = null,
            [FromQuery] string? paymentMode = null,
            [FromQuery] string? status = null)
        {
            DateTime targetDate = DateTime.Today;

            if (!string.IsNullOrWhiteSpace(date))
            {
                string[] validFormats = ["yyyyMMdd", "yyyy-MM-dd"];
                if (!DateTime.TryParseExact(date.Trim(), validFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out targetDate))
                {
                    return BadRequest(new ApiResponse.Response<object>
                    {
                        Success = false,
                        Message = "Invalid date format. Expected format: yyyyMMdd (e.g., 20261218)."
                    });
                }
            }

            try
            {
                var result = await _medilinkPaymentService.GetDailyReconAsync(targetDate, paymentMode, status);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "An unexpected error occurred while retrieving daily reconciliation transactions.",
                    Errors = [new ApiResponse.Error { Code = "500", Message = ex.Message }]
                });
            }
        }

        [HttpPost("approve")]
        public async Task<IActionResult> ApproveTransfer([FromBody] DTORequest.MedilinkApprovalRequest request)
        {
            if (request is null)
            {
                return BadRequest(new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "Approval payload is required."
                });
            }

            try
            {
                var result = await _medilinkPaymentService.ApproveTransferAsync(request);
                return result.Success ? Ok(result) : BadRequest(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "An unexpected error occurred while approving the transfer.",
                    Errors = [new ApiResponse.Error { Code = "500", Message = ex.Message }]
                });
            }
        }

        [HttpPost("cancel")]
        public async Task<IActionResult> CancelTransfer([FromBody] DTORequest.MedilinkApprovalRequest request)
        {
            if (request is null)
            {
                return BadRequest(new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "Cancellation payload is required."
                });
            }

            try
            {
                var result = await _medilinkPaymentService.CancelTransferAsync(request);
                return result.Success ? Ok(result) : BadRequest(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "An unexpected error occurred while cancelling the transfer.",
                    Errors = [new ApiResponse.Error { Code = "500", Message = ex.Message }]
                });
            }
        }
    }
}