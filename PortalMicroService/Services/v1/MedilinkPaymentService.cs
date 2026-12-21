using Common.Services.IService;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PortalMicroService.Services.IService.v1;
using System.Data;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ApiResponse = Common.DTOs.Response.Api;
using DTORequest = PortalMicroService.DTOs.Request.v1;
using DTOResponse = PortalMicroService.DTOs.Response.v1;
using ExternalDTO = PortalMicroservice.DTOs.External.v1;
using Model = PortalMicroService.Models.v1;

namespace PortalMicroService.Services.v1
{
    public class MedilinkPaymentService(
        IConfiguration configuration,
        ILogger<MedilinkPaymentService> logger,
        IHttpClientFactory httpClientFactory,
        ITransactionLogService transactionLogService) : IMedilinkPaymentService
    {
        private const string ModuleName = "MEDILINK";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private static readonly HashSet<string> AllowedPaymentModes = new(StringComparer.OrdinalIgnoreCase)
        {
            "INSTAPAY", "PESONET", "EQB"
        };

        private readonly ILogger<MedilinkPaymentService> _logger = logger;
        private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
        private readonly ITransactionLogService _transactionLogService = transactionLogService;

        private readonly string _conString = configuration["ConnectionStrings:Portal"]!;
        private readonly string _defaultCompanyId = configuration["PaymentConfig:DefaultCompanyId"] ?? "PH0011900";
        private readonly string _eqbTxnType = configuration["PaymentConfig:Temenos:EqbTransactionType"] ?? "AC";
        private readonly string _instapayTxnType = configuration["PaymentConfig:Temenos:InstapayTransactionType"] ?? "AC";
        private readonly string _pesonetTxnType = configuration["PaymentConfig:Temenos:PesonetTransactionType"] ?? "AC";
        private readonly string _instapaySettlementAcct = configuration["PaymentConfig:SettlementAccounts:Instapay"] ?? string.Empty;
        private readonly string _pesonetSettlementAcct = configuration["PaymentConfig:SettlementAccounts:Pesonet"] ?? string.Empty;

        private readonly string _temenosFtPath =
            configuration["MicroServiceConfig:TemenosMicroService:Endpoints:FundTransfer"]
            ?? configuration["MicroServiceConfig:TemonosMicroService:Endpoints:FundTransfer"]
            ?? "api/v1/casa/Transaction/fundTransfer";

        private readonly string _temenosRevPath =
            configuration["MicroServiceConfig:TemenosMicroService:Endpoints:Reversal"]
            ?? configuration["MicroServiceConfig:TemonosMicroService:Endpoints:Reversal"]
            ?? "api/v1/casa/Transaction/reverse";

        private readonly string _instapayFtPath =
            configuration["MicroServiceConfig:InstapayMicroService:Endpoints:FundTransfer"]
            ?? "api/Transaction/fundTransfer";

        private readonly string _pesonetFtPath =
            configuration["MicroServiceConfig:PesonetMicroService:Endpoints:FundTransfer"]
            ?? "api/Transaction/fundTransfer";

        public async Task<ApiResponse.Response<DTOResponse.MedilinkTransferResponse>> CreateTransferRequestAsync(DTORequest.MedilinkTransferRequest request)
        {
            var response = new ApiResponse.Response<DTOResponse.MedilinkTransferResponse>();

            try
            {
                string mode = (request.PaymentMode ?? string.Empty).Trim().ToUpperInvariant();
                if (!AllowedPaymentModes.Contains(mode))
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkTransferResponse>
                    {
                        Success = false,
                        Message = "Invalid PaymentMode. Allowed values: INSTAPAY, PESONET, EQB."
                    };
                }

                if (request.Amount <= 0)
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkTransferResponse>
                    {
                        Success = false,
                        Message = "Amount must be greater than zero."
                    };
                }

                if (string.IsNullOrWhiteSpace(request.SenderAccount) || string.IsNullOrWhiteSpace(request.RecipientAccount))
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkTransferResponse>
                    {
                        Success = false,
                        Message = "SenderAccount and RecipientAccount are required."
                    };
                }

                var entity = new Model.MedilinkTransaction
                {
                    Type = mode,
                    BranchCode = request.BranchCode.Trim(),
                    ReferenceNo = string.IsNullOrWhiteSpace(request.ReferenceNo)
                        ? $"MDL{DateTime.Now:yyyyMMddHHmmssfff}"
                        : request.ReferenceNo.Trim(),
                    AccountType = request.AccountType.Trim(),
                    CompanyId = request.CompanyId?.Trim(),
                    Amount = request.Amount,
                    SenderName = request.SenderName.Trim(),
                    SenderAccount = request.SenderAccount.Trim(),
                    RecipientName = request.RecipientName.Trim(),
                    RecipientAccount = request.RecipientAccount.Trim(),
                    RecipientBankCode = request.RecipientBankCode.Trim(),
                    RecipientBankName = request.RecipientBankName.Trim(),
                    RecipientAddress = request.RecipientAddress?.Trim(),
                    RecipientMobile = request.RecipientMobile?.Trim(),
                    IdentityProof = request.IdentityProof.Trim(),
                    Remarks = request.Remarks?.Trim(),
                    EncodedBy = request.EncodedBy,
                    EncodedDate = DateTime.Now,
                    TraceNo = DateTime.Now.ToString("HHmmssfff")[..6],
                    Status = "PENDING"
                };

                using var con = new SqlConnection(_conString);
                await con.OpenAsync();

                const string checkSql = "SELECT COUNT(1) FROM [dbo].[transaction_mdl] WHERE [ReferenceNo] = @ReferenceNo";
                using (var checkCmd = new SqlCommand(checkSql, con))
                {
                    checkCmd.Parameters.Add("@ReferenceNo", SqlDbType.NVarChar, 50).Value = entity.ReferenceNo;
                    int exists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync());
                    if (exists > 0)
                    {
                        return new ApiResponse.Response<DTOResponse.MedilinkTransferResponse>
                        {
                            Success = false,
                            Message = $"ReferenceNo '{entity.ReferenceNo}' already exists."
                        };
                    }
                }

                const string insertSql = @"
                    INSERT INTO [dbo].[transaction_mdl]
                    (
                        [Type], [BranchCode], [ReferenceNo], [AccountType], [CompanyId],
                        [Amount], [SenderName], [SenderAccount], [RecipientName], [RecipientAccount],
                        [RecipientBankCode], [RecipientBankName], [RecipientAddress], [RecipientMobile],
                        [IdentityProof], [Remarks], [EncodedBy], [EncodedDate], [TraceNo], [Status]
                    )
                    OUTPUT INSERTED.[Id]
                    VALUES
                    (
                        @Type, @BranchCode, @ReferenceNo, @AccountType, @CompanyId,
                        @Amount, @SenderName, @SenderAccount, @RecipientName, @RecipientAccount,
                        @RecipientBankCode, @RecipientBankName, @RecipientAddress, @RecipientMobile,
                        @IdentityProof, @Remarks, @EncodedBy, @EncodedDate, @TraceNo, @Status
                    );";

                using var cmd = new SqlCommand(insertSql, con);
                cmd.Parameters.Add("@Type", SqlDbType.NVarChar, 50).Value = entity.Type;
                cmd.Parameters.Add("@BranchCode", SqlDbType.NVarChar, 20).Value = entity.BranchCode;
                cmd.Parameters.Add("@ReferenceNo", SqlDbType.NVarChar, 50).Value = entity.ReferenceNo;
                cmd.Parameters.Add("@AccountType", SqlDbType.NVarChar, 50).Value = entity.AccountType;
                cmd.Parameters.Add("@CompanyId", SqlDbType.VarChar, 50).Value = (object?)entity.CompanyId ?? DBNull.Value;
                cmd.Parameters.Add("@Amount", SqlDbType.Decimal).Value = entity.Amount;
                cmd.Parameters.Add("@SenderName", SqlDbType.NVarChar, 100).Value = entity.SenderName;
                cmd.Parameters.Add("@SenderAccount", SqlDbType.NVarChar, 50).Value = entity.SenderAccount;
                cmd.Parameters.Add("@RecipientName", SqlDbType.NVarChar, 100).Value = entity.RecipientName;
                cmd.Parameters.Add("@RecipientAccount", SqlDbType.NVarChar, 50).Value = entity.RecipientAccount;
                cmd.Parameters.Add("@RecipientBankCode", SqlDbType.NVarChar, 10).Value = entity.RecipientBankCode;
                cmd.Parameters.Add("@RecipientBankName", SqlDbType.NVarChar, 100).Value = entity.RecipientBankName;
                cmd.Parameters.Add("@RecipientAddress", SqlDbType.NVarChar, 500).Value = (object?)entity.RecipientAddress ?? DBNull.Value;
                cmd.Parameters.Add("@RecipientMobile", SqlDbType.NVarChar, 20).Value = (object?)entity.RecipientMobile ?? DBNull.Value;
                cmd.Parameters.Add("@IdentityProof", SqlDbType.NVarChar, 100).Value = entity.IdentityProof;
                cmd.Parameters.Add("@Remarks", SqlDbType.NVarChar, 500).Value = (object?)entity.Remarks ?? DBNull.Value;
                cmd.Parameters.Add("@EncodedBy", SqlDbType.Int).Value = entity.EncodedBy;
                cmd.Parameters.Add("@EncodedDate", SqlDbType.DateTime2).Value = entity.EncodedDate;
                cmd.Parameters.Add("@TraceNo", SqlDbType.VarChar, 50).Value = (object?)entity.TraceNo ?? DBNull.Value;
                cmd.Parameters.Add("@Status", SqlDbType.NVarChar, 50).Value = entity.Status!;

                entity.Id = Convert.ToInt64(await cmd.ExecuteScalarAsync());

                _logger.LogInformation("Medilink transfer request saved | Id: {Id} | Ref: {Ref} | Mode: {Mode}", entity.Id, entity.ReferenceNo, entity.Type);

                response.Success = true;
                response.Message = "Transfer request saved and queued for approval.";
                response.Data = new DTOResponse.MedilinkTransferResponse
                {
                    Id = entity.Id,
                    ReferenceNo = entity.ReferenceNo,
                    TraceNo = entity.TraceNo ?? string.Empty,
                    PaymentMode = entity.Type,
                    Amount = entity.Amount,
                    Status = entity.Status!,
                    EncodedDate = entity.EncodedDate
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MedilinkPaymentService.CreateTransferRequestAsync Error | Ref: {Ref}", request.ReferenceNo);
                await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.CreateTransferRequestAsync", ex);
                throw;
            }

            return response;
        }

        public async Task<ApiResponse.Response<DTOResponse.MedilinkTransferStatusResponse>> GetTransferStatusAsync(string referenceNo)
        {
            var response = new ApiResponse.Response<DTOResponse.MedilinkTransferStatusResponse>();

            try
            {
                var txn = await GetTransactionEntityAsync(referenceNo);
                if (txn is null)
                {
                    response.Success = false;
                    response.Message = $"Transaction '{referenceNo}' not found.";
                    return response;
                }

                response.Success = true;
                response.Message = "Transaction status retrieved.";
                response.Data = new DTOResponse.MedilinkTransferStatusResponse
                {
                    //Id = txn.Id,
                    PaymentMode = txn.Type,
                    ReferenceNo = txn.ReferenceNo,
                    TraceNo = txn.TraceNo,
                    Amount = txn.Amount,
                    SenderName = txn.SenderName,
                    SenderAccount = txn.SenderAccount,
                    RecipientName = txn.RecipientName,
                    RecipientAccount = txn.RecipientAccount,
                    RecipientBankCode = txn.RecipientBankCode,
                    RecipientBankName = txn.RecipientBankName,
                    Status = txn.Status,
                    DebitStatus = txn.DebitStatus,
                    DebitStatusMessage = txn.DebitStatusMessage,
                    DebitRefNo = txn.DebitRefNo,
                    DebitReversed = txn.DebitReversed,
                    CreditStatus = txn.CreditStatus,
                    CreditStatusMessage = txn.CreditStatusMessage,
                    CreditRefNo = txn.CreditRefNo,
                    EncodedDate = txn.EncodedDate,
                    ProcessedDate = txn.ProcessedDate,
                    //UpdateDate = txn.UpdateDate
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MedilinkPaymentService.GetTransferStatusAsync Error | Ref: {Ref}", referenceNo);
                await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.GetTransferStatusAsync", ex);
                throw;
            }

            return response;
        }

        public async Task<ApiResponse.Response<List<DTOResponse.MedilinkReconTransactionResponse>>> GetDailyReconAsync(
            DateTime date,
            string? paymentMode = null,
            string? status = null)
        {
            var response = new ApiResponse.Response<List<DTOResponse.MedilinkReconTransactionResponse>> { Data = [] };

            try
            {
                DateTime startDate = date.Date;
                DateTime endDate = startDate.AddDays(1);

                const string sql = @"
                    SELECT
                        [Id], [Type], [BranchCode], [ReferenceNo], [TraceNo], [Amount],
                        [SenderAccount], [RecipientAccount], [RecipientBankCode], [RecipientBankName],
                        [Status], [DebitStatus], [DebitRefNo], [DebitReversed],
                        [CreditStatus], [CreditRefNo], [EncodedDate], [ProcessedDate]
                    FROM [dbo].[transaction_mdl]
                    WHERE [EncodedDate] >= @StartDate AND [EncodedDate] < @EndDate
                      AND (@PaymentMode IS NULL OR [Type] = @PaymentMode)
                      AND (@Status IS NULL OR [Status] = @Status)
                    ORDER BY [EncodedDate] ASC";

                using var con = new SqlConnection(_conString);
                using var cmd = new SqlCommand(sql, con);
                cmd.Parameters.Add("@StartDate", SqlDbType.DateTime2).Value = startDate;
                cmd.Parameters.Add("@EndDate", SqlDbType.DateTime2).Value = endDate;
                cmd.Parameters.Add("@PaymentMode", SqlDbType.NVarChar, 50).Value =
                    string.IsNullOrWhiteSpace(paymentMode) ? DBNull.Value : paymentMode.Trim().ToUpperInvariant();
                cmd.Parameters.Add("@Status", SqlDbType.NVarChar, 50).Value =
                    string.IsNullOrWhiteSpace(status) ? DBNull.Value : status.Trim().ToUpperInvariant();

                await con.OpenAsync();
                using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    response.Data.Add(new DTOResponse.MedilinkReconTransactionResponse
                    {
                        //Id = Convert.ToInt64(reader["Id"]),
                        PaymentMode = reader["Type"].ToString()!,
                        BranchCode = reader["BranchCode"].ToString()!,
                        ReferenceNo = reader["ReferenceNo"].ToString()!,
                        TraceNo = reader["TraceNo"] as string,
                        Amount = Convert.ToDecimal(reader["Amount"]),
                        SenderAccount = reader["SenderAccount"].ToString()!,
                        RecipientAccount = reader["RecipientAccount"].ToString()!,
                        RecipientBankCode = reader["RecipientBankCode"].ToString()!,
                        RecipientBankName = reader["RecipientBankName"].ToString()!,
                        Status = reader["Status"] as string,
                        DebitStatus = reader["DebitStatus"] as string,
                        DebitRefNo = reader["DebitRefNo"] as string,
                        DebitReversed = reader["DebitReversed"] == DBNull.Value ? null : Convert.ToInt32(reader["DebitReversed"]),
                        CreditStatus = reader["CreditStatus"] as string,
                        CreditRefNo = reader["CreditRefNo"] as string,
                        EncodedDate = Convert.ToDateTime(reader["EncodedDate"]),
                        ProcessedDate = reader["ProcessedDate"] == DBNull.Value ? null : Convert.ToDateTime(reader["ProcessedDate"])
                    });
                }

                response.Success = true;
                response.Message = $"Daily recon retrieved for {startDate:yyyy-MM-dd} ({response.Data.Count} records).";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MedilinkPaymentService.GetDailyReconAsync Error | Date: {Date}", date);
                await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.GetDailyReconAsync", ex);
                throw;
            }

            return response;
        }

        public async Task<ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>> ApproveTransferAsync(DTORequest.MedilinkApprovalRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.ReferenceNo))
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = "ReferenceNo is required."
                };
            }

            if (request.UserId <= 0)
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = "Valid UserId is required."
                };
            }

            string refNo = request.ReferenceNo.Trim();

            try
            {
                var existing = await GetTransactionEntityAsync(refNo);
                if (existing is null)
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = $"Transaction '{refNo}' not found.",
                        Data = new DTOResponse.MedilinkApprovalResponse { ReferenceNo = refNo, ApprovalResult = "NOT_FOUND" }
                    };
                }

                if (!string.Equals(existing.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = $"Transaction '{refNo}' cannot be approved. Current status: {existing.Status}.",
                        Data = new DTOResponse.MedilinkApprovalResponse
                        {
                            ReferenceNo = refNo,
                            ApprovalResult = "INVALID_STATUS",
                            TransactionStatus = existing.Status
                        }
                    };
                }

                string spResult;
                using (var con = new SqlConnection(_conString))
                using (var cmd = new SqlCommand("sp_Transaction_Approve", con))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add("@Module", SqlDbType.NVarChar, 50).Value = ModuleName;
                    cmd.Parameters.Add("@ReferenceNo", SqlDbType.VarChar, 50).Value = refNo;
                    cmd.Parameters.Add("@UserId", SqlDbType.Int).Value = request.UserId;
                    cmd.Parameters.Add("@Remark", SqlDbType.NVarChar, 500).Value = request.Remark?.Trim() ?? string.Empty;

                    await con.OpenAsync();
                    spResult = (await cmd.ExecuteScalarAsync())?.ToString()?.Trim().ToUpperInvariant() ?? "FAILED";
                }

                _logger.LogInformation("sp_Transaction_Approve Result | Ref: {Ref} | User: {UserId} | Result: {Result}", refNo, request.UserId, spResult);

                return spResult switch
                {
                    "CANNOT_APPROVE_OWN" => new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = "Self-approval is not allowed. You encoded this transaction.",
                        Data = new DTOResponse.MedilinkApprovalResponse { ReferenceNo = refNo, ApprovalResult = spResult, TransactionStatus = existing.Status }
                    },
                    "ALREADY_APPROVED" => new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = "You have already approved this transaction on a previous level.",
                        Data = new DTOResponse.MedilinkApprovalResponse { ReferenceNo = refNo, ApprovalResult = spResult, TransactionStatus = existing.Status }
                    },
                    "PARTIALLY_APPROVED" => new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = true,
                        Message = $"{refNo} partially approved. Awaiting next level checker.",
                        Data = new DTOResponse.MedilinkApprovalResponse { ReferenceNo = refNo, ApprovalResult = spResult, TransactionStatus = "PENDING" }
                    },
                    "APPROVED" => await ExecuteCoreAndChannelTransferAsync(refNo),
                    _ => new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = "You are not authorized to approve this transaction at its current approval level, or approval failed.",
                        Data = new DTOResponse.MedilinkApprovalResponse { ReferenceNo = refNo, ApprovalResult = spResult, TransactionStatus = existing.Status }
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MedilinkPaymentService.ApproveTransferAsync Error | Ref: {Ref}", refNo);
                await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.ApproveTransferAsync", ex);
                throw;
            }
        }

        public async Task<ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>> CancelTransferAsync(DTORequest.MedilinkApprovalRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.ReferenceNo))
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = "ReferenceNo is required."
                };
            }

            if (request.UserId <= 0)
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = "Valid UserId is required."
                };
            }

            if (string.IsNullOrWhiteSpace(request.Remark))
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = "Cancellation remark/reason is required."
                };
            }

            string refNo = request.ReferenceNo.Trim();

            try
            {
                var existing = await GetTransactionEntityAsync(refNo);
                if (existing is null)
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = $"Transaction '{refNo}' not found.",
                        Data = new DTOResponse.MedilinkApprovalResponse { ReferenceNo = refNo, ApprovalResult = "NOT_FOUND" }
                    };
                }

                if (!string.Equals(existing.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = false,
                        Message = $"Transaction '{refNo}' cannot be cancelled. Current status: {existing.Status}.",
                        Data = new DTOResponse.MedilinkApprovalResponse
                        {
                            ReferenceNo = refNo,
                            ApprovalResult = "INVALID_STATUS",
                            TransactionStatus = existing.Status
                        }
                    };
                }

                string spResult;
                using (var con = new SqlConnection(_conString))
                using (var cmd = new SqlCommand("sp_Transaction_Cancel", con))
                {
                    cmd.CommandType = CommandType.StoredProcedure;
                    cmd.Parameters.Add("@Module", SqlDbType.NVarChar, 50).Value = ModuleName;
                    cmd.Parameters.Add("@ReferenceNo", SqlDbType.VarChar, 50).Value = refNo;
                    cmd.Parameters.Add("@UserId", SqlDbType.Int).Value = request.UserId;
                    cmd.Parameters.Add("@Remark", SqlDbType.NVarChar, 500).Value = request.Remark.Trim();

                    await con.OpenAsync();
                    spResult = (await cmd.ExecuteScalarAsync())?.ToString()?.Trim().ToUpperInvariant() ?? "FAILED";
                }

                _logger.LogInformation("sp_Transaction_Cancel Result | Ref: {Ref} | User: {UserId} | Result: {Result}", refNo, request.UserId, spResult);

                if (spResult == "CANCELLED")
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                    {
                        Success = true,
                        Message = $"{refNo} cancelled successfully.",
                        Data = new DTOResponse.MedilinkApprovalResponse
                        {
                            ReferenceNo = refNo,
                            ApprovalResult = "CANCELLED",
                            TransactionStatus = "CANCELLED"
                        }
                    };
                }

                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = "You are not authorized to cancel this transaction at its current approval level, or cancellation failed.",
                    Data = new DTOResponse.MedilinkApprovalResponse
                    {
                        ReferenceNo = refNo,
                        ApprovalResult = spResult,
                        TransactionStatus = existing.Status
                    }
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "MedilinkPaymentService.CancelTransferAsync Error | Ref: {Ref}", refNo);
                await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.CancelTransferAsync", ex);
                throw;
            }
        }

        // =========================================================================
        // CORE & CHANNEL EXECUTION VIA MICROSERVICE HTTP API CALLS
        // =========================================================================
        private async Task<ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>> ExecuteCoreAndChannelTransferAsync(string referenceNo)
        {
            var stopwatch = Stopwatch.StartNew();
            DateTime txnStart = DateTime.Now;

            bool claimed = await TryClaimForProcessingAsync(referenceNo);
            if (!claimed)
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = $"Transaction '{referenceNo}' is already being processed or completed.",
                    Data = new DTOResponse.MedilinkApprovalResponse
                    {
                        ReferenceNo = referenceNo,
                        ApprovalResult = "APPROVED",
                        TransactionStatus = "PROCESSING"
                    }
                };
            }

            var txn = await GetTransactionEntityAsync(referenceNo);
            if (txn is null)
            {
                return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
                {
                    Success = false,
                    Message = $"Transaction '{referenceNo}' not found after approval."
                };
            }

            string mode = txn.Type.Trim().ToUpperInvariant();
            string companyId = string.IsNullOrWhiteSpace(txn.CompanyId) ? _defaultCompanyId : txn.CompanyId.Trim();
            string valueDate = DateTime.Now.ToString("yyyyMMdd");
            string debitUid = Guid.NewGuid().ToString();
            string creditUid = Guid.NewGuid().ToString();

            txn.TransactionStart = txnStart;
            txn.DebitUID = debitUid;
            txn.DebitReversed = 0;

            string temenosCreditAccount = mode switch
            {
                "EQB" => txn.RecipientAccount,
                "INSTAPAY" => _instapaySettlementAcct,
                "PESONET" => _pesonetSettlementAcct,
                _ => string.Empty
            };

            string temenosTxnType = mode switch
            {
                "EQB" => _eqbTxnType,
                "INSTAPAY" => _instapayTxnType,
                "PESONET" => _pesonetTxnType,
                _ => _eqbTxnType
            };

            if (string.IsNullOrWhiteSpace(temenosCreditAccount))
            {
                stopwatch.Stop();
                txn.Status = "FAILED";
                txn.DebitStatus = "ERROR";
                txn.DebitStatusMessage = Truncate($"Missing settlement/credit account configuration for {mode}.", 500);
                txn.TransactionEnd = DateTime.Now;
                txn.ProcessedDate = txn.TransactionEnd;
                txn.TransactionTime = (decimal)stopwatch.Elapsed.TotalSeconds;
                txn.UpdateDate = DateTime.Now;

                await UpdateTransactionResultAsync(txn);
                return BuildApprovalResponse(txn, false, txn.DebitStatusMessage!);
            }

            // STEP 1: DEBIT via Temenos Microservice API
            bool debitSucceeded = false;
            try
            {
                var debitReq = new ExternalDTO.TemenosFundTransferRequest
                {
                    TransactionType = temenosTxnType,
                    DebitValueDate = valueDate,
                    CreditValueDate = valueDate,
                    Amount = txn.Amount.ToString("0.00"),
                    DebitAccountNumber = txn.SenderAccount,
                    DebitCurrency = "PHP",
                    CreditAccountNumber = temenosCreditAccount,
                    CreditCurrency = "PHP",
                    ReferenceNo = txn.ReferenceNo
                };

                var debitRes = await CallTemenosFundTransferAsync(debitUid, companyId, debitReq);

                debitSucceeded = debitRes.Success;
                txn.DebitStatus = debitSucceeded ? "SUCCESS" : "FAILED";
                txn.DebitRefNo = Truncate(debitRes.Data?.ReferenceNo ?? string.Empty, 50);
                txn.DebitStatusMessage = Truncate(
                    debitSucceeded
                        ? debitRes.Message ?? "Debit successful."
                        : debitRes.Errors?.FirstOrDefault()?.Message ?? debitRes.Message ?? "Debit declined by Temenos Microservice.",
                    500);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Temenos API Debit Exception | Ref: {Ref} | UID: {UID}", txn.ReferenceNo, debitUid);
                await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.TemenosDebitApi", ex);

                txn.DebitStatus = "ERROR";
                txn.DebitStatusMessage = Truncate(ex.Message, 500);
            }

            if (!debitSucceeded)
            {
                stopwatch.Stop();
                txn.Status = "FAILED";
                txn.TransactionEnd = DateTime.Now;
                txn.ProcessedDate = txn.TransactionEnd;
                txn.TransactionTime = (decimal)stopwatch.Elapsed.TotalSeconds;
                txn.UpdateDate = DateTime.Now;

                await UpdateTransactionResultAsync(txn);
                return BuildApprovalResponse(txn, false, $"Approved, but Core Banking debit failed: {txn.DebitStatusMessage}");
            }

            // STEP 2: CREDIT via EQB (In-House) / InstaPay API / PESONet API
            if (mode == "EQB")
            {
                stopwatch.Stop();
                txn.Status = "PROCESSED";
                txn.CreditUID = debitUid;
                txn.CreditStatus = "SUCCESS";
                txn.CreditStatusMessage = "Credited via Temenos In-House FT.";
                txn.CreditRefNo = txn.DebitRefNo;
                txn.TransactionEnd = DateTime.Now;
                txn.ProcessedDate = txn.TransactionEnd;
                txn.TransactionTime = (decimal)stopwatch.Elapsed.TotalSeconds;
                txn.UpdateDate = DateTime.Now;

                await UpdateTransactionResultAsync(txn);
                return BuildApprovalResponse(txn, true, $"{txn.ReferenceNo} approved and processed successfully via EQB.");
            }

            bool creditSucceeded = false;
            txn.CreditUID = creditUid;

            try
            {
                if (mode == "INSTAPAY")
                {
                    var ipReq = new ExternalDTO.InstapayFundTransferRequest
                    {
                        TraceNo = txn.TraceNo ?? DateTime.Now.ToString("HHmmss"),
                        SenderName = txn.SenderName,
                        SenderAccountNo = txn.SenderAccount,
                        SenderAccountType = txn.AccountType,
                        ReceiverName = txn.RecipientName,
                        ReceiverBankCode = txn.RecipientBankCode,
                        ReceiverAccountNo = txn.RecipientAccount,
                        ReceiverMobileNo = txn.RecipientMobile ?? string.Empty,
                        Amount = txn.Amount.ToString("0.00")
                    };

                    var ipRes = await CallInstapayFundTransferAsync(creditUid, ipReq);
                    string ipStatus = (ipRes.Status ?? "FAILED").Trim().ToUpperInvariant();

                    txn.CreditStatus = Truncate(ipStatus, 10);
                    txn.CreditRefNo = Truncate(ipRes.ReferenceNo ?? string.Empty, 50);
                    txn.CreditStatusMessage = Truncate(
                        string.IsNullOrWhiteSpace(ipRes.Code) ? (ipRes.Message ?? string.Empty) : $"{ipRes.Code} - {ipRes.Message}",
                        500);

                    creditSucceeded = ipStatus is "TRANSFER" or "STATUS" or "SUCCESS";
                }
                else if (mode == "PESONET")
                {
                    var pnReq = new ExternalDTO.PesonetFundTransferRequest
                    {
                        Amount = txn.Amount,
                        SenderName = txn.SenderName,
                        SenderAccountNo = txn.SenderAccount,
                        ReceiverName = txn.RecipientName,
                        ReceiverAddress = string.IsNullOrWhiteSpace(txn.RecipientAddress) ? "PH" : txn.RecipientAddress,
                        ReceiverAccountNo = txn.RecipientAccount,
                        Bicfi = txn.RecipientBankCode
                    };

                    var pnRes = await CallPesonetFundTransferAsync(creditUid, pnReq);
                    string pnStatus = (pnRes.Status ?? "FAILED").Trim().ToUpperInvariant();

                    txn.CreditStatus = Truncate(pnStatus, 10);
                    txn.CreditRefNo = Truncate(pnRes.ReferenceNo ?? string.Empty, 50);
                    txn.CreditStatusMessage = Truncate(pnRes.Message ?? string.Empty, 500);

                    creditSucceeded = pnStatus == "SUCCESS";
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Mode} API Credit Exception | Ref: {Ref} | UID: {UID}", mode, txn.ReferenceNo, creditUid);
                await _transactionLogService.LogExceptionAsync($"MedilinkPaymentService.{mode}CreditApi", ex);

                txn.CreditStatus = "ERROR";
                txn.CreditStatusMessage = Truncate(ex.Message, 500);
            }

            // STEP 3: AUTO-REVERSAL via Temenos Microservice API if external credit failed
            if (!creditSucceeded && !string.IsNullOrWhiteSpace(txn.DebitRefNo))
            {
                try
                {
                    _logger.LogWarning("{Mode} credit failed | Initiating Temenos API Reversal | DebitRef: {DebitRef}", mode, txn.DebitRefNo);
                    var revRes = await CallTemenosReversalAsync(companyId, txn.DebitRefNo);
                    txn.DebitReversed = revRes.Success ? 1 : 2;
                }
                catch (Exception revEx)
                {
                    _logger.LogError(revEx, "Temenos API Reversal Exception | DebitRef: {DebitRef}", txn.DebitRefNo);
                    await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.TemenosReversalApi", revEx);
                    txn.DebitReversed = 2;
                }
            }

            stopwatch.Stop();
            txn.Status = creditSucceeded ? "PROCESSED" : "FAILED";
            txn.TransactionEnd = DateTime.Now;
            txn.ProcessedDate = txn.TransactionEnd;
            txn.TransactionTime = (decimal)stopwatch.Elapsed.TotalSeconds;
            txn.UpdateDate = DateTime.Now;

            await UpdateTransactionResultAsync(txn);

            string finalMsg = creditSucceeded
                ? $"{txn.ReferenceNo} approved and processed successfully via {mode}."
                : $"{txn.ReferenceNo} debit succeeded, but {mode} credit failed ({txn.CreditStatusMessage}). Reversal status: {(txn.DebitReversed == 1 ? "REVERSED" : "MANUAL_REVERSAL_REQUIRED")}.";

            return BuildApprovalResponse(txn, creditSucceeded, finalMsg);
        }

        #region Downstream Microservice HTTP Helpers

        private async Task<ApiResponse.Response<ExternalDTO.TemenosFundTransferData>> CallTemenosFundTransferAsync(
            string uId,
            string companyId,
            ExternalDTO.TemenosFundTransferRequest payload)
        {
            var client = _httpClientFactory.CreateClient("TemenosClient");
            string endpoint = _temenosFtPath.TrimStart('/');

            using var requestMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            requestMsg.Headers.TryAddWithoutValidation("uniqueIdentifier", uId);
            requestMsg.Headers.TryAddWithoutValidation("companyId", companyId);
            requestMsg.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

            _logger.LogInformation("Calling Temenos API FundTransfer | Endpoint: {Endpoint} | UID: {UID}", endpoint, uId);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("Temenos API FundTransfer Response ({StatusCode}) | UID: {UID} | Body: {Body}", (int)httpResponse.StatusCode, uId, rawBody);

            var parsed = TryDeserialize<ApiResponse.Response<ExternalDTO.TemenosFundTransferData>>(rawBody);
            if (parsed is not null)
            {
                return parsed;
            }

            return new ApiResponse.Response<ExternalDTO.TemenosFundTransferData>
            {
                Success = false,
                Message = $"Temenos API returned HTTP {(int)httpResponse.StatusCode}: {Truncate(rawBody, 300)}"
            };
        }

        private async Task<ApiResponse.Response<object>> CallTemenosReversalAsync(string companyId, string debitRefNo)
        {
            var client = _httpClientFactory.CreateClient("TemenosClient");
            string endpoint = _temenosRevPath
                .Replace("{referenceNo}", Uri.EscapeDataString(debitRefNo), StringComparison.OrdinalIgnoreCase)
                .TrimStart('/');

            using var requestMsg = new HttpRequestMessage(HttpMethod.Delete, endpoint);
            requestMsg.Headers.TryAddWithoutValidation("companyId", companyId);
            requestMsg.Headers.TryAddWithoutValidation("uniqueIdentifier", debitRefNo);

            _logger.LogInformation("Calling Temenos API Reversal | Endpoint: {Endpoint} | DebitRef: {Ref}", endpoint, debitRefNo);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("Temenos API Reversal Response ({StatusCode}) | DebitRef: {Ref} | Body: {Body}", (int)httpResponse.StatusCode, debitRefNo, rawBody);

            var parsed = TryDeserialize<ApiResponse.Response<object>>(rawBody);
            if (parsed is not null)
            {
                return parsed;
            }

            return new ApiResponse.Response<object>
            {
                Success = httpResponse.IsSuccessStatusCode,
                Message = $"Temenos Reversal API returned HTTP {(int)httpResponse.StatusCode}: {Truncate(rawBody, 300)}"
            };
        }

        private async Task<ExternalDTO.ChannelTransactionResponse> CallInstapayFundTransferAsync(
            string uId,
            ExternalDTO.InstapayFundTransferRequest payload)
        {
            var client = _httpClientFactory.CreateClient("InstapayClient");
            string endpoint = _instapayFtPath.TrimStart('/');

            using var requestMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            requestMsg.Headers.TryAddWithoutValidation("uniqueIdentifier", uId);
            requestMsg.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

            _logger.LogInformation("Calling InstaPay API FundTransfer | Endpoint: {Endpoint} | UID: {UID}", endpoint, uId);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("InstaPay API FundTransfer Response ({StatusCode}) | UID: {UID} | Body: {Body}", (int)httpResponse.StatusCode, uId, rawBody);

            return ParseChannelResponse(rawBody, httpResponse.StatusCode);
        }

        private async Task<ExternalDTO.ChannelTransactionResponse> CallPesonetFundTransferAsync(
            string uId,
            ExternalDTO.PesonetFundTransferRequest payload)
        {
            var client = _httpClientFactory.CreateClient("PesonetClient");
            string endpoint = _pesonetFtPath.TrimStart('/');

            using var requestMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            requestMsg.Headers.TryAddWithoutValidation("uniqueIdentifier", uId);
            requestMsg.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

            _logger.LogInformation("Calling PESONet API FundTransfer | Endpoint: {Endpoint} | UID: {UID}", endpoint, uId);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("PESONet API FundTransfer Response ({StatusCode}) | UID: {UID} | Body: {Body}", (int)httpResponse.StatusCode, uId, rawBody);

            return ParseChannelResponse(rawBody, httpResponse.StatusCode);
        }

        private static ExternalDTO.ChannelTransactionResponse ParseChannelResponse(string rawBody, System.Net.HttpStatusCode statusCode)
        {
            // Supports both wrapped ApiResponse.Response<ChannelTransactionResponse> and direct ChannelTransactionResponse
            var wrapped = TryDeserialize<ApiResponse.Response<ExternalDTO.ChannelTransactionResponse>>(rawBody);
            if (wrapped?.Data is not null)
            {
                return wrapped.Data;
            }

            var direct = TryDeserialize<ExternalDTO.ChannelTransactionResponse>(rawBody);
            if (direct is not null && (!string.IsNullOrWhiteSpace(direct.Status) || !string.IsNullOrWhiteSpace(direct.ReferenceNo)))
            {
                return direct;
            }

            return new ExternalDTO.ChannelTransactionResponse
            {
                Status = "ERROR",
                Message = $"Downstream API returned HTTP {(int)statusCode}: {Truncate(rawBody, 300)}"
            };
        }

        private static T? TryDeserialize<T>(string rawBody)
        {
            if (string.IsNullOrWhiteSpace(rawBody)) return default;
            try
            {
                return JsonSerializer.Deserialize<T>(rawBody, JsonOptions);
            }
            catch
            {
                return default;
            }
        }

        #endregion

        #region Private DB & Mapping Helpers

        private async Task<bool> TryClaimForProcessingAsync(string referenceNo)
        {
            const string sql = @"
                UPDATE [dbo].[transaction_mdl]
                SET [Status] = 'PROCESSING', [UpdateDate] = GETDATE()
                WHERE [ReferenceNo] = @ReferenceNo AND [Status] = 'APPROVED';";

            using var con = new SqlConnection(_conString);
            using var cmd = new SqlCommand(sql, con);
            cmd.Parameters.Add("@ReferenceNo", SqlDbType.NVarChar, 50).Value = referenceNo;

            await con.OpenAsync();
            int affected = await cmd.ExecuteNonQueryAsync();
            return affected == 1;
        }

        private async Task<Model.MedilinkTransaction?> GetTransactionEntityAsync(string referenceNo)
        {
            const string sql = "SELECT TOP 1 * FROM [dbo].[transaction_mdl] WHERE [ReferenceNo] = @ReferenceNo";

            using var con = new SqlConnection(_conString);
            using var cmd = new SqlCommand(sql, con);
            cmd.Parameters.Add("@ReferenceNo", SqlDbType.NVarChar, 50).Value = referenceNo.Trim();

            await con.OpenAsync();
            using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) return null;

            return new Model.MedilinkTransaction
            {
                Id = Convert.ToInt64(reader["Id"]),
                Type = reader["Type"].ToString()!,
                BranchCode = reader["BranchCode"].ToString()!,
                ReferenceNo = reader["ReferenceNo"].ToString()!,
                AccountType = reader["AccountType"].ToString()!,
                CompanyId = reader["CompanyId"] as string,
                Amount = Convert.ToDecimal(reader["Amount"]),
                SenderName = reader["SenderName"].ToString()!,
                SenderAccount = reader["SenderAccount"].ToString()!,
                RecipientName = reader["RecipientName"].ToString()!,
                RecipientAccount = reader["RecipientAccount"].ToString()!,
                RecipientBankCode = reader["RecipientBankCode"].ToString()!,
                RecipientBankName = reader["RecipientBankName"].ToString()!,
                RecipientAddress = reader["RecipientAddress"] as string,
                RecipientMobile = reader["RecipientMobile"] as string,
                IdentityProof = reader["IdentityProof"].ToString()!,
                Remarks = reader["Remarks"] as string,
                EncodedBy = Convert.ToInt32(reader["EncodedBy"]),
                EncodedDate = Convert.ToDateTime(reader["EncodedDate"]),
                ProcessedDate = reader["ProcessedDate"] == DBNull.Value ? null : Convert.ToDateTime(reader["ProcessedDate"]),
                TraceNo = reader["TraceNo"] as string,
                Status = reader["Status"] as string,
                DebitUID = reader["DebitUID"] as string,
                DebitStatus = reader["DebitStatus"] as string,
                DebitStatusMessage = reader["DebitStatusMessage"] as string,
                DebitRefNo = reader["DebitRefNo"] as string,
                DebitReversed = reader["DebitReversed"] == DBNull.Value ? null : Convert.ToInt32(reader["DebitReversed"]),
                CreditUID = reader["CreditUID"] as string,
                CreditStatus = reader["CreditStatus"] as string,
                CreditStatusMessage = reader["CreditStatusMessage"] as string,
                CreditRefNo = reader["CreditRefNo"] as string,
                SChargeUID = reader["SChargeUID"] as string,
                SChargeStatus = reader["SChargeStatus"] as string,
                SChargeStatusMessage = reader["SChargeStatusMessage"] as string,
                SChargeRefNo = reader["SChargeRefNo"] as string,
                SChargeReversed = reader["SChargeReversed"] == DBNull.Value ? null : Convert.ToInt32(reader["SChargeReversed"]),
                SFeeUID = reader["SFeeUID"] as string,
                SFeeStatus = reader["SFeeStatus"] as string,
                SFeeStatusMessage = reader["SFeeStatusMessage"] as string,
                SFeeRefNo = reader["SFeeRefNo"] as string,
                SFeeReversed = reader["SFeeReversed"] == DBNull.Value ? null : Convert.ToInt32(reader["SFeeReversed"]),
                TransactionStart = reader["TransactionStart"] == DBNull.Value ? null : Convert.ToDateTime(reader["TransactionStart"]),
                TransactionEnd = reader["TransactionEnd"] == DBNull.Value ? null : Convert.ToDateTime(reader["TransactionEnd"]),
                TransactionTime = reader["TransactionTime"] == DBNull.Value ? null : Convert.ToDecimal(reader["TransactionTime"]),
                UpdateDate = reader["UpdateDate"] == DBNull.Value ? null : Convert.ToDateTime(reader["UpdateDate"])
            };
        }

        private async Task UpdateTransactionResultAsync(Model.MedilinkTransaction txn)
        {
            const string sql = @"
                UPDATE [dbo].[transaction_mdl]
                SET
                    [Status] = @Status,
                    [ProcessedDate] = @ProcessedDate,
                    [DebitUID] = @DebitUID,
                    [DebitStatus] = @DebitStatus,
                    [DebitStatusMessage] = @DebitStatusMessage,
                    [DebitRefNo] = @DebitRefNo,
                    [DebitReversed] = @DebitReversed,
                    [CreditUID] = @CreditUID,
                    [CreditStatus] = @CreditStatus,
                    [CreditStatusMessage] = @CreditStatusMessage,
                    [CreditRefNo] = @CreditRefNo,
                    [TransactionStart] = @TransactionStart,
                    [TransactionEnd] = @TransactionEnd,
                    [TransactionTime] = @TransactionTime,
                    [UpdateDate] = @UpdateDate
                WHERE [Id] = @Id";

            using var con = new SqlConnection(_conString);
            using var cmd = new SqlCommand(sql, con);

            cmd.Parameters.Add("@Id", SqlDbType.BigInt).Value = txn.Id;
            cmd.Parameters.Add("@Status", SqlDbType.NVarChar, 50).Value = (object?)txn.Status ?? DBNull.Value;
            cmd.Parameters.Add("@ProcessedDate", SqlDbType.DateTime2).Value = (object?)txn.ProcessedDate ?? DBNull.Value;
            cmd.Parameters.Add("@DebitUID", SqlDbType.VarChar, 50).Value = (object?)txn.DebitUID ?? DBNull.Value;
            cmd.Parameters.Add("@DebitStatus", SqlDbType.VarChar, 10).Value = (object?)txn.DebitStatus ?? DBNull.Value;
            cmd.Parameters.Add("@DebitStatusMessage", SqlDbType.VarChar, 500).Value = (object?)txn.DebitStatusMessage ?? DBNull.Value;
            cmd.Parameters.Add("@DebitRefNo", SqlDbType.VarChar, 50).Value = (object?)txn.DebitRefNo ?? DBNull.Value;
            cmd.Parameters.Add("@DebitReversed", SqlDbType.Int).Value = (object?)txn.DebitReversed ?? DBNull.Value;
            cmd.Parameters.Add("@CreditUID", SqlDbType.VarChar, 50).Value = (object?)txn.CreditUID ?? DBNull.Value;
            cmd.Parameters.Add("@CreditStatus", SqlDbType.VarChar, 10).Value = (object?)txn.CreditStatus ?? DBNull.Value;
            cmd.Parameters.Add("@CreditStatusMessage", SqlDbType.VarChar, 500).Value = (object?)txn.CreditStatusMessage ?? DBNull.Value;
            cmd.Parameters.Add("@CreditRefNo", SqlDbType.VarChar, 50).Value = (object?)txn.CreditRefNo ?? DBNull.Value;
            cmd.Parameters.Add("@TransactionStart", SqlDbType.DateTime2).Value = (object?)txn.TransactionStart ?? DBNull.Value;
            cmd.Parameters.Add("@TransactionEnd", SqlDbType.DateTime2).Value = (object?)txn.TransactionEnd ?? DBNull.Value;
            cmd.Parameters.Add("@TransactionTime", SqlDbType.Decimal).Value = (object?)txn.TransactionTime ?? DBNull.Value;
            cmd.Parameters.Add("@UpdateDate", SqlDbType.DateTime2).Value = (object?)txn.UpdateDate ?? DateTime.Now;

            await con.OpenAsync();
            await cmd.ExecuteNonQueryAsync();
        }

        private static ApiResponse.Response<DTOResponse.MedilinkApprovalResponse> BuildApprovalResponse(
            Model.MedilinkTransaction txn, bool success, string message)
        {
            return new ApiResponse.Response<DTOResponse.MedilinkApprovalResponse>
            {
                Success = success,
                Message = message,
                Data = new DTOResponse.MedilinkApprovalResponse
                {
                    ReferenceNo = txn.ReferenceNo,
                    ApprovalResult = "APPROVED",
                    TransactionStatus = txn.Status,
                    PaymentMode = txn.Type,
                    DebitStatus = txn.DebitStatus,
                    DebitRefNo = txn.DebitRefNo,
                    DebitStatusMessage = txn.DebitStatusMessage,
                    DebitReversed = txn.DebitReversed,
                    CreditStatus = txn.CreditStatus,
                    CreditRefNo = txn.CreditRefNo,
                    CreditStatusMessage = txn.CreditStatusMessage,
                    ProcessedDate = txn.ProcessedDate
                }
            };
        }

        private static string Truncate(string? value, int maxLength)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Length <= maxLength ? value : value[..maxLength];
        }

        #endregion
    }
}