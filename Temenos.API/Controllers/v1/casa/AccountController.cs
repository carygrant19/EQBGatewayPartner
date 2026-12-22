using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Temenos.API.Services.IService.v1.casa;
using ApiResponse = Common.DTOs.Response.Api;

namespace Temenos.API.Controllers.v1.casa
{
    [Authorize]
    [Route("api/v1/casa/[controller]")]
    [ApiController]
    public class AccountController(IAccountService accountService) : ControllerBase
    {
        private readonly IAccountService _accountService = accountService;

        [HttpGet("details")]
        public async Task<IActionResult> Details([FromQuery] string accountNo)
        {
            if (string.IsNullOrWhiteSpace(accountNo))
            {
                return BadRequest(new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "Account number is required."
                });
            }

            try
            {
                var result = await _accountService.Details(accountNo.Trim());

                if (result.Success)
                {
                    return Ok(result);
                }

                return NotFound(result);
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
                            Message = ex.Message
                        }
                    ]
                };

                return StatusCode(500, dtoResponse);
            }
        }

        [HttpGet("inquireBalance")]
        public async Task<IActionResult> InquireBalance([FromQuery] string accountNo)
        {
            if (string.IsNullOrWhiteSpace(accountNo))
            {
                return BadRequest(new ApiResponse.Response<object>
                {
                    Success = false,
                    Message = "Account number is required."
                });
            }

            try
            {
                var result = await _accountService.InquireBalance(accountNo.Trim());

                if (result.Success)
                {
                    return Ok(result);
                }

                return NotFound(result);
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
                            Message = ex.Message
                        }
                    ]
                };

                return StatusCode(500, dtoResponse);
            }
        }
    }
}