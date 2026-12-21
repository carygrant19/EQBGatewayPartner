using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiResponse = Common.DTOs.Response.Api;

namespace PortalMicroService.Controllers.v1
{
    //[Authorize]
    [Route("api/v1/ps/banks")]
    [ApiController]
    public class BankController(Services.v1.IBankService bankService) : ControllerBase
    {
        private readonly Services.v1.IBankService _bankService = bankService;

        [HttpGet("instapay")]
        public async Task<IActionResult> BANCNET()
        {
            return await GetBanksByChannelAsync("INSTAPAY");
        }

        [HttpGet("pesonet")]
        public async Task<IActionResult> PCHC()
        {
            return await GetBanksByChannelAsync("PESONET");
        }

        private async Task<IActionResult> GetBanksByChannelAsync(string channel)
        {
            try
            {
                var result = await _bankService.GetBanks(channel);

                if (result == null || !result.Any())
                {
                    return NotFound(new ApiResponse.Response<List<DTO.Response.v1.BankList>>
                    {
                        Success = false,
                        Message = $"No {channel} banks found.",
                        Data = []
                    });
                }

                return Ok(new ApiResponse.Response<List<DTO.Response.v1.BankList>>
                {
                    Success = true,
                    Message = $"{channel} bank list retrieved ({result.Count} records).",
                    Data = result
                });
            }
            catch (Exception ex)
            {
                var dtoResponse = new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "An unexpected system error occurred while processing the request.",
                    Errors =
                    [
                        new ApiResponse.Error
                        {
                            Code = "500",
                            Message = ex.Message
                        }
                    ]
                };

                return StatusCode(500, dtoResponse);
            }
        }
    }
}