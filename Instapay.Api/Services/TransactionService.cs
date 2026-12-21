using Instapay.Api.Services.IService;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using System.Data;
using System.Text;
using Model = Instapay.Api.Models;
using Request = Instapay.Api.DTOs.Request;
using Response = Instapay.Api.DTOs.Response;


namespace Instapay.Api.Services
{
    public class TransactionService(IConfiguration configuration, ILogger<TransactionService> logger) : ITransactionService
    {
        private readonly ILogger<TransactionService> _logger = logger;
        private readonly string _ftEndpoint = configuration["Endpoints:FundTransfer"]!;
        private readonly string _authorization = $"{configuration["Config:Authorization"]!}";
        private readonly string _apiSecret = $"{configuration["Config:API_SECRET"]!}";
        private readonly string _audience = $"{configuration["Config:Audience"]!}";
        private readonly string _mallMerchantId = $"{configuration["Config:MallMerchantId"]!}";

        public async Task<Response.Transaction> FundTransfer(string uId, Request.Transaction dtoRequest)
        {

            Response.Transaction dtoResponse = new();

            try
            {
                string claims = $"{DateTime.Today:yyyyMMdd}{dtoRequest.TraceNo}";

                Model.Transaction.Request request = new()
                {
                    rqtag = _audience,
                    claims = claims,
                    srcacctname = dtoRequest.SenderName!.Length > 20 ? dtoRequest.SenderName[..20] : dtoRequest.SenderName,
                    srcacctnum = dtoRequest.SenderAccountNo!,
                    srcaccttype = dtoRequest.SenderAccountType,
                    srcBirthDt = dtoRequest.SenderBirthDate,
                    srcCityOfBirth = dtoRequest.SenderBirthPlace,
                    srcCtryOfBirth = dtoRequest.SenderBirthCountry,
                    destname = dtoRequest.ReceiverName!.Length > 30 ? dtoRequest.ReceiverName[..30] : dtoRequest.ReceiverName,
                    destbnkcode = dtoRequest.ReceiverBankCode,
                    destacctno = dtoRequest.ReceiverAccountNo,
                    destMobile = dtoRequest.ReceiverMobileNo,
                    tottxnamt = dtoRequest.Amount.ToString(),
                    merchantid = _mallMerchantId,
                };

                _logger.LogInformation("Initiating FundTransfer | uniqueIdentifier: {uId}  | Payload: {@request}", uId, System.Text.Json.JsonSerializer.Serialize(request));

                StringContent content = new(JsonConvert.SerializeObject(request), Encoding.UTF8, "application/json");

                var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
                };

                using HttpClient _client = new(handler)
                {
                    Timeout = TimeSpan.FromSeconds(60)

                };

                _client.DefaultRequestHeaders.TryAddWithoutValidation("ofi-api-key", _authorization);

                HttpResponseMessage httpResponse;
                httpResponse = await _client.PostAsync(_ftEndpoint, content);

                var result = "";
                result = httpResponse.Content.ReadAsStringAsync().Result;
                result = JsonConvert.DeserializeObject(httpResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult())!.ToString()!;

                Model.Transaction.Response response = JsonConvert.DeserializeObject<Model.Transaction.Response>(result)!;

                dtoResponse = new()
                {
                    Status = !response.trxst.Trim().ToUpper().Equals("RJCT", StringComparison.CurrentCultureIgnoreCase) ? "TRANSFER" : response.stcd.Trim().ToUpper().Equals("0000", StringComparison.CurrentCultureIgnoreCase) ? "STATUS" : "FAILED",
                    ReferenceNo = response.msgid.ToString(),
                    Code = response.trxst.Trim(),
                    Message = response.stmsg
                };

                _logger.LogInformation("FundTransfer {Status} | uniqueIdentifier: {uId} | Response: {response}", dtoResponse.Status, uId, result);

            }
            catch (TaskCanceledException ex)
            {
                dtoResponse = new()
                {
                    Status = "ERROR",
                    Message = ex.Message
                };

                _logger.LogError(ex, "FundTransfer Socket Exception | uniqueIdentifier: {UniqueIdentifier} | Response: {@Request}", uId, dtoResponse);
            }
            catch (System.Net.Sockets.SocketException ex) when (ex.ErrorCode == 995)
            {

                dtoResponse = new()
                {
                    Status = "ERROR",
                    Message = ex.Message
                };

                _logger.LogError(ex, "FundTransfer Socket Exception | uniqueIdentifier: {UniqueIdentifier} | Response: {@Request}", uId, dtoResponse);
            }
            catch (Exception ex)
            {

                dtoResponse = new()
                {
                    Status = "ERROR",
                    Message = ex.Message
                };

                _logger.LogError(ex, "FundTransfer Unexpected Error | uniqueIdentifier: {UniqueIdentifier} | Response: {@Request}", uId, dtoResponse);

            }

            return dtoResponse;
        }


        //Recon via Web hook

        //public async Task<Response.Result> Reconcile(FundTransferRecon model)
        //{
        //    var result = new Response.Result();
        //    try
        //    {
        //        string query = model.rqtag == "01" ? "BatchDetailsRecon" : "sp_BB_InstapayRecon";

        //        using SqlConnection connection = new(_conString);
        //        using SqlCommand command = new(query, connection)
        //        {
        //            CommandType = CommandType.StoredProcedure
        //        };

        //        command.Parameters.AddWithValue("@Id", model.msgid);
        //        command.Parameters.AddWithValue("@StatusMessage", $"[{model.trxst}] {model.stcd} - {model.stmsg}");


        //        //manual fail
        //        //model.trxst = "RJCT";
        //        if (!model.trxst!.Trim().Equals("RJCT", StringComparison.CurrentCultureIgnoreCase))
        //        {
        //            command.Parameters.AddWithValue("@Status", "SUCCESS");
        //            result.Status = "SUCCESS";
        //            result.Message = $"Transaction updated.";

        //            //await ProcessCharges(record);
        //            if (model.rqtag != "01")
        //            {
        //                var trans = await _applicationDbContext.Set<BBModel.Instapay>()
        //                    .FirstOrDefaultAsync(b => b.CreditUID == model.msgid);
        //                if (trans != null)
        //                    await ProcessCharges(trans);
        //            }
        //        }
        //        else
        //        {
        //            string companyId = string.Empty;
        //            string debitUID = string.Empty;
        //            string debitRefNo = string.Empty;
        //            //Scharge
        //            string sChargeUID = string.Empty;
        //            string sChargeRefNo = string.Empty;
        //            //SFee
        //            string sFeeUID = string.Empty;
        //            string sFeeRefNo = string.Empty;

        //            Model.TransactionLog reversalLog = new()
        //            {
        //                Url = _revEndpoint,
        //                Request = "",
        //                RequestDate = DateTime.Now
        //            };
        //            result.Status = "SUCCESS";
        //            result.Message = $"Transaction updated.";

        //            if (model.rqtag == "01")
        //            {
        //                //BULKUPLOAD
        //                var recordBU = await _applicationDbContext.Set<BUModel.BatchDetail>()
        //                    .FirstOrDefaultAsync(b => b.CreditUID == model.msgid);

        //                if (recordBU == null)
        //                {
        //                    result.Status = "FAILED";
        //                    result.Message = "BatchDetail record not found.";
        //                    //return result;

        //                }
        //                else
        //                {
        //                    //wala nang reversal ng charge, since di na magchacharge pag debiting ng amount pa lang

        //                    var batch = await _applicationDbContext.Set<BUModel.Batch>()
        //                       .FirstOrDefaultAsync(b => b.BatchNo == recordBU.BatchNo);

        //                    if (batch == null)
        //                    {
        //                        result.Status = "FAILED";
        //                        result.Message = "Batch record not found.";
        //                        //return result;
        //                    }

        //                    companyId = batch.CompanyId!;
        //                    debitUID = recordBU.DebitUID!;
        //                    debitRefNo = recordBU.DebitRefNo!;

        //                    var reversalResponse = await _temenosService.Reversal(companyId, debitRefNo);
        //                    await UpdateStatus(int.Parse(recordBU.Id.ToString()), debitUID, "REV", reversalResponse);

        //                    reversalLog.UniqueIdentifier = debitUID;
        //                    reversalLog.ReferenceNo = debitRefNo;
        //                    reversalLog.Response = JsonConvert.SerializeObject(reversalResponse);
        //                    reversalLog.ResponseDate = DateTime.Now;

        //                    await LogRequest(reversalLog);
        //                }

        //            }
        //            else
        //            {
        //                //RTC
        //                var recordRTC = _applicationDbContext.Set<BBModel.Instapay>()
        //                    .FirstOrDefault(b => b.CreditUID == model.msgid);

        //                if (recordRTC == null)
        //                {
        //                    result.Status = "FAILED";
        //                    result.Message = "Instapay record not found.";
        //                    //return result;
        //                }
        //                else
        //                {

        //                    //wag icomment
        //                    companyId = recordRTC.CompanyId!;
        //                    debitUID = recordRTC.DebitUID!;
        //                    debitRefNo = recordRTC.DebitRefNo!;

        //                    //    sChargeUID = recordRTC.SChargeUID!;
        //                    //    sChargeRefNo = recordRTC.SChargeRefNo!;

        //                    //    sFeeUID = recordRTC.SFeeUID!;
        //                    //    sFeeRefNo = recordRTC.SFeeRefNo!;

        //                    var reversalResponse = await _temenosService.Reversal(companyId, debitRefNo);
        //                    //    //reverse Scharge
        //                    //    var reversalChargeResponse = await _temenosService.Reversal(companyId, sChargeRefNo);
        //                    //    //reserse SFee
        //                    //    var reversalFeeResponse = await _temenosService.Reversal(companyId, sFeeRefNo);



        //                    await UpdateStatusRTC(int.Parse(recordRTC.Id.ToString()), debitUID, "REV_DEBIT", reversalResponse);

        //                    reversalLog.UniqueIdentifier = debitUID;
        //                    reversalLog.ReferenceNo = debitRefNo;
        //                    reversalLog.Response = JsonConvert.SerializeObject(reversalResponse);
        //                    reversalLog.ResponseDate = DateTime.Now;

        //                    await LogRequest(reversalLog);

        //                    //    //Scharge
        //                    //    if (Convert.ToString(recordRTC.SChargeStatus).ToUpper() == "SUCCESS")
        //                    //    {
        //                    //        await UpdateStatusRTC(int.Parse(recordRTC.Id.ToString()), sChargeUID, "REV_SCHARGE", reversalChargeResponse);

        //                    //        reversalLog.UniqueIdentifier = sChargeUID;
        //                    //        reversalLog.ReferenceNo = sChargeRefNo;
        //                    //        reversalLog.Response = JsonConvert.SerializeObject(reversalChargeResponse);
        //                    //        reversalLog.ResponseDate = DateTime.Now;

        //                    //        await LogRequest(reversalLog);
        //                    //    }


        //                    //    //SFee
        //                    //    if (Convert.ToString(recordRTC.SFeeStatus).ToUpper() == "SUCCESS")
        //                    //    {
        //                    //        await UpdateStatusRTC(int.Parse(recordRTC.Id.ToString()), sFeeUID, "REV_SFEE", reversalFeeResponse);

        //                    //        reversalLog.UniqueIdentifier = sFeeUID;
        //                    //        reversalLog.ReferenceNo = sFeeRefNo;
        //                    //        reversalLog.Response = JsonConvert.SerializeObject(reversalFeeResponse);
        //                    //        reversalLog.ResponseDate = DateTime.Now;

        //                    //        await LogRequest(reversalLog);
        //                    //    }

        //                }


        //            }

        //            command.Parameters.AddWithValue("@Status", "FAILED");
        //        }

        //        await connection.OpenAsync();
        //        await command.ExecuteNonQueryAsync();

        //        return result;
        //    }
        //    catch (Exception ex)
        //    {
        //        // Optional: log ex
        //        result = new Response.Result
        //        {
        //            Status = "ERROR",
        //            Message = "Internal Server Error"
        //        };
        //        return result;
        //    }
        //}
    }
}
