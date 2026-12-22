using Common.Services.IService;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PortalMicroService.Data;
using PortalMicroService.Services.IService.v1;
using System.Data;
using System.Diagnostics;
using System.Globalization;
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
        ITransactionLogService transactionLogService,
        PortalDbContext dbContext) : IMedilinkPaymentService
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
        private readonly PortalDbContext _dbContext = dbContext;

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

        private readonly string _temenosAccountDetailsPath =
            configuration["MicroServiceConfig:TemenosMicroService:Endpoints:AccountDetails"]
            ?? configuration["MicroServiceConfig:TemonosMicroService:Endpoints:AccountDetails"]
            ?? "api/v1/casa/Account/details";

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

                string referenceNo = string.IsNullOrWhiteSpace(request.ReferenceNo)
                    ? $"MDL{DateTime.Now:yyyyMMddHHmmssfff}"
                    : request.ReferenceNo.Trim();

                bool exists = await _dbContext.MedilinkTransactions
                    .AsNoTracking()
                    .AnyAsync(t => t.ReferenceNo == referenceNo);

                if (exists)
                {
                    return new ApiResponse.Response<DTOResponse.MedilinkTransferResponse>
                    {
                        Success = false,
                        Message = $"ReferenceNo '{referenceNo}' already exists."
                    };
                }

                var entity = new Model.MedilinkTransaction
                {
                    Type = mode,
                    BranchCode = request.BranchCode.Trim(),
                    ReferenceNo = referenceNo,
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

                _dbContext.MedilinkTransactions.Add(entity);
                await _dbContext.SaveChangesAsync();

                _logger.LogInformation("Medilink transfer request saved | Id: {Id} | Ref: {Ref} | Mode: {Mode}", entity.Id, entity.ReferenceNo, entity.Type);

                response.Success = true;
                response.Message = "Transfer request saved and queued for approval.";
                response.Data = new DTOResponse.MedilinkTransferResponse
                {
                    //Id = entity.Id,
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
                string trimmedRef = referenceNo.Trim();
                var txn = await _dbContext.MedilinkTransactions
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.ReferenceNo == trimmedRef);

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

                var query = _dbContext.MedilinkTransactions
                    .AsNoTracking()
                    .Where(t => t.EncodedDate >= startDate && t.EncodedDate < endDate);

                if (!string.IsNullOrWhiteSpace(paymentMode))
                {
                    string modeFilter = paymentMode.Trim().ToUpperInvariant();
                    query = query.Where(t => t.Type == modeFilter);
                }

                if (!string.IsNullOrWhiteSpace(status))
                {
                    string statusFilter = status.Trim().ToUpperInvariant();
                    query = query.Where(t => t.Status == statusFilter);
                }

                response.Data = await query
                    .OrderBy(t => t.EncodedDate)
                    .Select(t => new DTOResponse.MedilinkReconTransactionResponse
                    {
                        //Id = t.Id,
                        PaymentMode = t.Type,
                        BranchCode = t.BranchCode,
                        ReferenceNo = t.ReferenceNo,
                        TraceNo = t.TraceNo,
                        Amount = t.Amount,
                        SenderAccount = t.SenderAccount,
                        RecipientAccount = t.RecipientAccount,
                        RecipientBankCode = t.RecipientBankCode,
                        RecipientBankName = t.RecipientBankName,
                        Status = t.Status,
                        DebitStatus = t.DebitStatus,
                        DebitRefNo = t.DebitRefNo,
                        DebitReversed = t.DebitReversed,
                        CreditStatus = t.CreditStatus,
                        CreditRefNo = t.CreditRefNo,
                        EncodedDate = t.EncodedDate,
                        ProcessedDate = t.ProcessedDate
                    })
                    .ToListAsync();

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
                var existing = await _dbContext.MedilinkTransactions
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.ReferenceNo == refNo);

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

                string spResult = await ExecuteApprovalSpAsync("sp_Transaction_Approve", refNo, request.UserId, request.Remark?.Trim() ?? string.Empty);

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
                var existing = await _dbContext.MedilinkTransactions
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.ReferenceNo == refNo);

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

                string spResult = await ExecuteApprovalSpAsync("sp_Transaction_Cancel", refNo, request.UserId, request.Remark.Trim());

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

            // Atomic Claim via EF Core ExecuteUpdateAsync (APPROVED -> PROCESSING)
            int claimedRows = await _dbContext.MedilinkTransactions
                .Where(t => t.ReferenceNo == referenceNo && t.Status == "APPROVED")
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(t => t.Status, "PROCESSING")
                    .SetProperty(t => t.UpdateDate, DateTime.Now));

            if (claimedRows != 1)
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

            // Load tracked entity for EF Core update
            var txn = await _dbContext.MedilinkTransactions
                .FirstOrDefaultAsync(t => t.ReferenceNo == referenceNo);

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

                await _dbContext.SaveChangesAsync();
                return BuildApprovalResponse(txn, false, txn.DebitStatusMessage!);
            }

            // STEP 0 (INSTAPAY ONLY): Fetch sender account details from Temenos before debiting
            string senderBirthDate = string.Empty;
            string senderBirthPlace = string.Empty;
            string senderBirthCountry = string.Empty;
            string receiverMobileNo = txn.RecipientMobile?.Trim() ?? string.Empty;

            if (mode == "INSTAPAY")
            {
                TemenosAccountDetailsData? accountDetails = null;
                string? accountDetailsError = null;

                try
                {
                    var detailsRes = await CallTemenosAccountDetailsAsync(txn.SenderAccount);
                    if (detailsRes.Success && detailsRes.Data is not null)
                    {
                        accountDetails = detailsRes.Data;
                    }
                    else
                    {
                        accountDetailsError = detailsRes.Errors?.FirstOrDefault()?.Message
                            ?? detailsRes.Message
                            ?? $"Unable to retrieve account details for {txn.SenderAccount}.";
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Temenos API Account Details Exception | Ref: {Ref} | AccountNo: {AccountNo}", txn.ReferenceNo, txn.SenderAccount);
                    await _transactionLogService.LogExceptionAsync("MedilinkPaymentService.TemenosAccountDetailsApi", ex);
                    accountDetailsError = ex.Message;
                }

                if (accountDetails is null)
                {
                    stopwatch.Stop();
                    txn.Status = "FAILED";
                    txn.DebitStatus = "ERROR";
                    txn.DebitStatusMessage = Truncate($"Failed to retrieve sender account details for INSTAPAY: {accountDetailsError}", 500);
                    txn.TransactionEnd = DateTime.Now;
                    txn.ProcessedDate = txn.TransactionEnd;
                    txn.TransactionTime = (decimal)stopwatch.Elapsed.TotalSeconds;
                    txn.UpdateDate = DateTime.Now;

                    await _dbContext.SaveChangesAsync();
                    return BuildApprovalResponse(txn, false, txn.DebitStatusMessage!);
                }

                bool isIndividual = string.Equals(accountDetails.Description?.Trim(), "individual", StringComparison.OrdinalIgnoreCase);

                senderBirthDate = FormatBirthDate(isIndividual ? accountDetails.BirthDate : accountDetails.InCorpDate);
                senderBirthPlace = (isIndividual ? accountDetails.BirthPlace : accountDetails.InCorpPlace)?.Trim() ?? string.Empty;
                senderBirthCountry = accountDetails.Nationality?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(receiverMobileNo))
                {
                    receiverMobileNo = !string.IsNullOrWhiteSpace(accountDetails.Sms)
                        ? accountDetails.Sms.Trim()
                        : accountDetails.Phone?.Trim() ?? string.Empty;
                }

                if (string.IsNullOrWhiteSpace(receiverMobileNo))
                {
                    _logger.LogWarning("No mobile number available for INSTAPAY request | Ref: {Ref} | SenderAccount: {AccountNo}", txn.ReferenceNo, txn.SenderAccount);
                }

                var missingFields = new List<string>();
                if (string.IsNullOrWhiteSpace(senderBirthDate)) missingFields.Add("SenderBirthDate");
                if (string.IsNullOrWhiteSpace(senderBirthPlace)) missingFields.Add("SenderBirthPlace");
                if (string.IsNullOrWhiteSpace(senderBirthCountry)) missingFields.Add("SenderBirthCountry");

                if (missingFields.Count > 0)
                {
                    stopwatch.Stop();
                    txn.Status = "FAILED";
                    txn.DebitStatus = "ERROR";
                    txn.DebitStatusMessage = Truncate(
                        $"Incomplete sender account details from Temenos for INSTAPAY ({txn.SenderAccount}). Missing: {string.Join(", ", missingFields)}.",
                        500);
                    txn.TransactionEnd = DateTime.Now;
                    txn.ProcessedDate = txn.TransactionEnd;
                    txn.TransactionTime = (decimal)stopwatch.Elapsed.TotalSeconds;
                    txn.UpdateDate = DateTime.Now;

                    await _dbContext.SaveChangesAsync();
                    return BuildApprovalResponse(txn, false, txn.DebitStatusMessage!);
                }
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

                await _dbContext.SaveChangesAsync();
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

                await _dbContext.SaveChangesAsync();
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
                        SenderBirthDate = senderBirthDate,
                        SenderBirthPlace = senderBirthPlace,
                        SenderBirthCountry = senderBirthCountry,
                        ReceiverName = txn.RecipientName,
                        ReceiverBankCode = txn.RecipientBankCode,
                        ReceiverAccountNo = txn.RecipientAccount,
                        ReceiverMobileNo = receiverMobileNo,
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

            await _dbContext.SaveChangesAsync();

            string finalMsg = creditSucceeded
                ? $"{txn.ReferenceNo} approved and processed successfully via {mode}."
                : $"{txn.ReferenceNo} debit succeeded, but {mode} credit failed ({txn.CreditStatusMessage}). Reversal status: {(txn.DebitReversed == 1 ? "REVERSED" : "MANUAL_REVERSAL_REQUIRED")}.";

            return BuildApprovalResponse(txn, creditSucceeded, finalMsg);
        }

        #region Downstream Microservice HTTP Helpers

        private async Task<ApiResponse.Response<TemenosAccountDetailsData>> CallTemenosAccountDetailsAsync(string accountNo)
        {
            var client = _httpClientFactory.CreateClient("TemenosClient");
            string endpoint = $"{_temenosAccountDetailsPath.TrimStart('/')}?accountNo={Uri.EscapeDataString(accountNo.Trim())}";

            using var requestMsg = new HttpRequestMessage(HttpMethod.Get, endpoint);

            _logger.LogInformation("Calling Temenos API Account Details | Endpoint: {Endpoint} | AccountNo: {AccountNo}", endpoint, accountNo);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("Temenos API Account Details Response ({StatusCode}) | AccountNo: {AccountNo} | Body: {Body}", (int)httpResponse.StatusCode, accountNo, rawBody);

            var parsed = TryDeserialize<ApiResponse.Response<TemenosAccountDetailsData>>(rawBody);
            if (parsed is not null)
            {
                return parsed;
            }

            return new ApiResponse.Response<TemenosAccountDetailsData>
            {
                Success = false,
                Message = $"Temenos Account Details API returned HTTP {(int)httpResponse.StatusCode}: {Truncate(rawBody, 300)}"
            };
        }

        private async Task<ApiResponse.Response<ExternalDTO.TemenosFundTransferData>> CallTemenosFundTransferAsync(
            string uId,
            string companyId,
            ExternalDTO.TemenosFundTransferRequest payload)
        {
            var client = _httpClientFactory.CreateClient("TemenosClient");
            string endpoint = _temenosFtPath.TrimStart('/');
            string payloadJson = JsonSerializer.Serialize(payload, JsonOptions);

            using var requestMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            requestMsg.Headers.TryAddWithoutValidation("uId", uId);
            requestMsg.Headers.TryAddWithoutValidation("companyId", companyId);
            requestMsg.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            _logger.LogInformation("Calling Temenos API FundTransfer | Endpoint: {Endpoint} | uId: {UID}", endpoint, uId);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("Temenos API FundTransfer Response ({StatusCode}) | uId: {UID} | Body: {Body}", (int)httpResponse.StatusCode, uId, rawBody);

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

        private async Task<ApiResponse.Response<object>> CallTemenosReversalAsync(
            string companyId,
            string debitRefNo)
        {
            var client = _httpClientFactory.CreateClient("TemenosClient");
            string endpoint = $"{_temenosRevPath.TrimStart('/')}?referenceNo={Uri.EscapeDataString(debitRefNo)}";

            using var requestMsg = new HttpRequestMessage(HttpMethod.Delete, endpoint);
            requestMsg.Headers.TryAddWithoutValidation("companyId", companyId);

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
            string endpoint = $"{_instapayFtPath.TrimStart('/')}?uId={Uri.EscapeDataString(uId)}";
            string payloadJson = JsonSerializer.Serialize(payload, JsonOptions);

            using var requestMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            requestMsg.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            _logger.LogInformation("Calling InstaPay API FundTransfer | Endpoint: {Endpoint} | uId: {UID}", endpoint, uId);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("InstaPay API FundTransfer Response ({StatusCode}) | uId: {UID} | Body: {Body}", (int)httpResponse.StatusCode, uId, rawBody);

            return ParseChannelResponse(rawBody, httpResponse.StatusCode);
        }

        private async Task<ExternalDTO.ChannelTransactionResponse> CallPesonetFundTransferAsync(
            string uId,
            ExternalDTO.PesonetFundTransferRequest payload)
        {
            var client = _httpClientFactory.CreateClient("PesonetClient");
            string endpoint = $"{_pesonetFtPath.TrimStart('/')}?uId={Uri.EscapeDataString(uId)}";
            string payloadJson = JsonSerializer.Serialize(payload, JsonOptions);

            using var requestMsg = new HttpRequestMessage(HttpMethod.Post, endpoint);
            requestMsg.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

            _logger.LogInformation("Calling PESONet API FundTransfer | Endpoint: {Endpoint} | uId: {UID}", endpoint, uId);

            using var httpResponse = await client.SendAsync(requestMsg);
            string rawBody = await httpResponse.Content.ReadAsStringAsync();

            _logger.LogInformation("PESONet API FundTransfer Response ({StatusCode}) | uId: {UID} | Body: {Body}", (int)httpResponse.StatusCode, uId, rawBody);

            return ParseChannelResponse(rawBody, httpResponse.StatusCode);
        }

        private static ExternalDTO.ChannelTransactionResponse ParseChannelResponse(string rawBody, System.Net.HttpStatusCode statusCode)
        {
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

        private sealed class TemenosAccountDetailsData
        {
            public string? AccountNo { get; set; }
            public string? Description { get; set; }
            public string? BirthDate { get; set; }
            public string? BirthPlace { get; set; }
            public string? InCorpDate { get; set; }
            public string? InCorpPlace { get; set; }
            public string? Nationality { get; set; }
            public string? Phone { get; set; }
            public string? Sms { get; set; }
        }

        #endregion

        #region Private EF Core SP & Mapping Helpers

        private async Task<string> ExecuteApprovalSpAsync(string spName, string referenceNo, int userId, string remark)
        {
            var pModule = new SqlParameter("@Module", SqlDbType.NVarChar, 50) { Value = ModuleName };
            var pRefNo = new SqlParameter("@ReferenceNo", SqlDbType.VarChar, 50) { Value = referenceNo };
            var pUserId = new SqlParameter("@UserId", SqlDbType.Int) { Value = userId };
            var pRemark = new SqlParameter("@Remark", SqlDbType.NVarChar, 500) { Value = remark };

            var results = await _dbContext.Database
                .SqlQueryRaw<string>($"EXEC [dbo].[{spName}] @Module, @ReferenceNo, @UserId, @Remark", pModule, pRefNo, pUserId, pRemark)
                .ToListAsync();

            return results.FirstOrDefault()?.Trim().ToUpperInvariant() ?? "FAILED";
        }

        private static string FormatBirthDate(string? rawDate)
        {
            if (string.IsNullOrWhiteSpace(rawDate))
                return string.Empty;

            string trimmed = rawDate.Trim();

            if (DateTime.TryParseExact(trimmed, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedYmd))
                return parsedYmd.ToString("yyyy-MM-dd");

            if (DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedAny))
                return parsedAny.ToString("yyyy-MM-dd");

            return trimmed;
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