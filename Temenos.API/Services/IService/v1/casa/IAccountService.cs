using Response = Temenos.API.DTOs.Response.v1.casa;
using ApiResponse = Common.DTOs.Response.Api;
using ModelResponse = Temenos.API.Models.v1.Response.casa;

namespace Temenos.API.Services.IService.v1.casa
{
    public interface IAccountService
    {
        Task<ApiResponse.Response<Response.AccountDetails>> Details(string accountNo);
        Task<ApiResponse.Response<Response.BalanceInquiry>> InquireBalance(string accountNo);
        Task<ModelResponse.AccountDetails?> LoadAccountDetails(string accountNo);
    }
}
