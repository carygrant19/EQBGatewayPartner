namespace PortalMicroService.DTOs.Response.v1
{
    public class MedilinkTransferResponse
    {
        //public long Id { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public string TraceNo { get; set; } = string.Empty;
        public string PaymentMode { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime EncodedDate { get; set; }
    }

    public class MedilinkTransferStatusResponse
    {
        //public long Id { get; set; }
        public string ReferenceNo { get; set; } = string.Empty;
        public string? TraceNo { get; set; }
        public string PaymentMode { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public string SenderAccount { get; set; } = string.Empty;
        public string RecipientName { get; set; } = string.Empty;
        public string RecipientAccount { get; set; } = string.Empty;
        public string RecipientBankCode { get; set; } = string.Empty;
        public string RecipientBankName { get; set; } = string.Empty;
        public string? Status { get; set; }
        public string? DebitStatus { get; set; }
        public string? DebitStatusMessage { get; set; }
        public string? DebitRefNo { get; set; }
        public int? DebitReversed { get; set; }
        public string? CreditStatus { get; set; }
        public string? CreditStatusMessage { get; set; }
        public string? CreditRefNo { get; set; }
        public DateTime EncodedDate { get; set; }
        public DateTime? ProcessedDate { get; set; }
        //public DateTime? UpdateDate { get; set; }
    }

    public class MedilinkReconTransactionResponse
    {
        //public long Id { get; set; }
        public string PaymentMode { get; set; } = string.Empty;
        public string BranchCode { get; set; } = string.Empty;
        public string ReferenceNo { get; set; } = string.Empty;
        public string? TraceNo { get; set; }
        public decimal Amount { get; set; }
        public string SenderAccount { get; set; } = string.Empty;
        public string RecipientAccount { get; set; } = string.Empty;
        public string RecipientBankCode { get; set; } = string.Empty;
        public string RecipientBankName { get; set; } = string.Empty;
        public string? Status { get; set; }
        public string? DebitStatus { get; set; }
        public string? DebitRefNo { get; set; }
        public int? DebitReversed { get; set; }
        public string? CreditStatus { get; set; }
        public string? CreditRefNo { get; set; }
        public DateTime EncodedDate { get; set; }
        public DateTime? ProcessedDate { get; set; }
    }

    public class MedilinkApprovalResponse
    {
        public string ReferenceNo { get; set; } = string.Empty;
        public string ApprovalResult { get; set; } = string.Empty;
        public string? TransactionStatus { get; set; }
        public string? PaymentMode { get; set; }
        public string? DebitStatus { get; set; }
        public string? DebitRefNo { get; set; }
        public string? DebitStatusMessage { get; set; }
        public int? DebitReversed { get; set; }
        public string? CreditStatus { get; set; }
        public string? CreditRefNo { get; set; }
        public string? CreditStatusMessage { get; set; }
        public DateTime? ProcessedDate { get; set; }
    }
}