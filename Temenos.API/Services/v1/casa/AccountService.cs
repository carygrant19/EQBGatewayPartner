using Common.Services.IService;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using System;
using System.Data;
using System.Net.Http;
using System.Threading.Tasks;
using Temenos.API.Services.IService.v1.casa;
using ApiResponse = Common.DTOs.Response.Api;
using DTOResponse = Temenos.API.DTOs.Response.v1.casa;
using ModelResponse = Temenos.API.Models.v1.Response.casa;

namespace Temenos.API.Services.v1.casa
{
    public class AccountService(
        IConfiguration configuration,
        ILogger<AccountService> logger,
        IHttpClientFactory httpClientFactory,
        ITransactionLogService transactionLogService) : IAccountService
    {
        private const string AccountDetailsQuery = @"
            SELECT A.ACCOUNT_NUMBER,
                   S.DESCRIPTION,
                   C.DATE_OF_BIRTH,
                   C.PLACE_OF_BIRTH,
                   C.BIRTH_INCORP_DATE,
                   C.PLACE_OF_INCORP,
                   C.NATIONALITY,
                   C.PHONE_1,
                   C.SMS_1
            FROM V_FH01_ACCOUNT AS A
            LEFT JOIN V_FBNK_CUSTOMER AS C ON C.RECID = A.CUSTOMER
            LEFT JOIN V_FBNK_SECTOR AS S ON S.RECID = C.SECTOR
            WHERE A.ACCOUNT_NUMBER = @accountNo";

        private readonly ILogger<AccountService> _logger = logger;
        private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
        private readonly ITransactionLogService _transactionLogService = transactionLogService;
        private readonly string _conString = configuration["ConnectionStrings:Temenos"]!;
        private readonly string _balanceInquiry = configuration["Endpoints:v1_BalanceInquiry"]!;

        public async Task<ApiResponse.Response<DTOResponse.AccountDetails>> Details(string accountNo)
        {
            ApiResponse.Response<DTOResponse.AccountDetails> dtoResponse = new();
            DateTime requestDate = DateTime.Now;
            string transactionStatus = "FAILED";
            string rawResponse = string.Empty;

            long logId = await _transactionLogService.LogRequestAsync(
                accountNo,
                "SQL:AccountService.LoadAccountDetails",
                $"@accountNo={accountNo}\n{AccountDetailsQuery.Trim()}",
                requestDate
            );

            _logger.LogInformation("Retrieving account details for AccountNo: {accountNo}", accountNo);

            try
            {
                ModelResponse.AccountDetails? accountDetails = await LoadAccountDetails(accountNo);

                if (accountDetails != null && !string.IsNullOrEmpty(accountDetails.AccountNo))
                {
                    _logger.LogInformation("Account details successfully retrieved for AccountNo: {accountNo}", accountNo);

                    dtoResponse = new ApiResponse.Response<DTOResponse.AccountDetails>
                    {
                        Success = true,
                        Message = "Account details retrieved.",
                        Data = new DTOResponse.AccountDetails
                        {
                            AccountNo = accountDetails.AccountNo,
                            Description = accountDetails.Description,
                            BirthDate = string.IsNullOrWhiteSpace(accountDetails.BirthDate) ? null : accountDetails.BirthDate,
                            BirthPlace = string.IsNullOrWhiteSpace(accountDetails.BirthPlace) ? null : accountDetails.BirthPlace,
                            InCorpDate = string.IsNullOrWhiteSpace(accountDetails.InCorpDate) ? null : accountDetails.InCorpDate,
                            InCorpPlace = string.IsNullOrWhiteSpace(accountDetails.InCorpPlace) ? null : accountDetails.InCorpPlace,
                            Nationality = accountDetails.Nationality,
                            Phone = accountDetails.Phone,
                            Sms = accountDetails.Sms
                        }
                    };
                    transactionStatus = "SUCCESS";
                }
                else
                {
                    dtoResponse = new ApiResponse.Response<DTOResponse.AccountDetails>
                    {
                        Success = false,
                        Message = $"The requested account details (Account No: {accountNo}) could not be found."
                    };
                    transactionStatus = "NOT_FOUND";
                    _logger.LogWarning("Failed to retrieve account details for Account No: {accountNo}", accountNo);
                }

                rawResponse = JsonConvert.SerializeObject(dtoResponse);
            }
            catch (Exception ex)
            {
                transactionStatus = "ERROR";
                rawResponse = ex.Message;
                _logger.LogError(ex, "Account details unexpected Error | Account No: {accountNo} | Response: {Response}", accountNo, ex.Message);

                await _transactionLogService.LogExceptionAsync("AccountService.Details", ex);
                throw;
            }
            finally
            {
                await _transactionLogService.LogResponseAsync(logId, rawResponse, DateTime.Now, transactionStatus);
            }

            return dtoResponse;
        }

        public async Task<ApiResponse.Response<DTOResponse.BalanceInquiry>> InquireBalance(string accountNo)
        {
            ApiResponse.Response<DTOResponse.BalanceInquiry> dtoResponse = new();
            _logger.LogInformation("Retrieving balance inquiry for AccountNo: {accountNo}", accountNo);

            try
            {
                var client = _httpClientFactory.CreateClient("ExternalClient");
                client.Timeout = Timeout.InfiniteTimeSpan;
                client.DefaultRequestHeaders.TryAddWithoutValidation("uniqueIdentifier", accountNo);

                HttpResponseMessage httpResponse = await client.GetAsync($"{_balanceInquiry}/{accountNo}");

                var result = await httpResponse.Content.ReadAsStringAsync();
                var cleanedResult = JsonConvert.DeserializeObject(result)?.ToString() ?? result;

                ModelResponse.balanceInquiry response = JsonConvert.DeserializeObject<ModelResponse.balanceInquiry>(cleanedResult)!;

                _logger.LogInformation("Balance Inquiry {Status} | Account No: {accountNo} | Response: {response}", response, accountNo, result);

                if (string.IsNullOrEmpty(response?.Error?.Code))
                {
                    dtoResponse = new ApiResponse.Response<DTOResponse.BalanceInquiry>
                    {
                        Success = true,
                        Message = "Balance details retrieved.",
                        Data = new DTOResponse.BalanceInquiry
                        {
                            AccountNo = accountNo,
                            Balance = response!.Body[0].Balance.ToString(),
                            AccountName = response.Body[0].AccountName.ToString(),
                            AccountType = response.Body[0].AccountType.ToString(),
                            Currency = response.Body[0].Currency.ToString(),
                            Classification = response.Body[0].Classification.ToString()
                        }
                    };
                }
                else
                {
                    dtoResponse = new ApiResponse.Response<DTOResponse.BalanceInquiry>
                    {
                        Success = false,
                        Message = "Failed to retrieve details.",
                        Errors =
                        [
                            new ApiResponse.Error
                            {
                                Code = response.Error.Code,
                                Message = response.Error.Message ?? "Failed to retrieve details."
                            }
                        ]
                    };
                }
            }
            catch (TaskCanceledException ex)
            {
                _logger.LogError(ex, "Balance Inquiry Socket Exception | Account No: {accountNo} | Response: {Response}", accountNo, ex.Message);
                await _transactionLogService.LogExceptionAsync("AccountService.InquireBalance.Timeout", ex);
                throw;
            }
            catch (System.Net.Sockets.SocketException ex) when (ex.ErrorCode == 995)
            {
                _logger.LogError(ex, "Balance Inquiry Socket Exception | Account No: {accountNo} | Response: {Response}", accountNo, ex.Message);
                await _transactionLogService.LogExceptionAsync("AccountService.InquireBalance.Socket", ex);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Balance Inquiry Unexpected Error | Account No: {accountNo} | Response: {Response}", accountNo, ex.Message);
                await _transactionLogService.LogExceptionAsync("AccountService.InquireBalance", ex);
                throw;
            }

            return dtoResponse;
        }

        public async Task<ModelResponse.AccountDetails?> LoadAccountDetails(string accountNo)
        {
            using SqlConnection con = new(_conString);
            using SqlCommand cmd = new(AccountDetailsQuery, con);
            cmd.CommandType = CommandType.Text;
            cmd.Parameters.AddWithValue("@accountNo", accountNo);

            await con.OpenAsync();
            using SqlDataReader reader = await cmd.ExecuteReaderAsync();

            if (!await reader.ReadAsync())
            {
                return null;
            }

            return new ModelResponse.AccountDetails
            {
                AccountNo = reader["ACCOUNT_NUMBER"]?.ToString() ?? string.Empty,
                Description = reader["DESCRIPTION"]?.ToString() ?? string.Empty,
                BirthDate = reader["DATE_OF_BIRTH"]?.ToString() ?? string.Empty,
                BirthPlace = reader["PLACE_OF_BIRTH"]?.ToString() ?? string.Empty,
                InCorpDate = reader["BIRTH_INCORP_DATE"]?.ToString() ?? string.Empty,
                InCorpPlace = reader["PLACE_OF_INCORP"]?.ToString() ?? string.Empty,
                Nationality = reader["NATIONALITY"]?.ToString() ?? string.Empty,
                Phone = reader["PHONE_1"]?.ToString() ?? string.Empty,
                Sms = reader["SMS_1"]?.ToString() ?? string.Empty
            };
        }
    }
}