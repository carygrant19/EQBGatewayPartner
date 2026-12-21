namespace PortalMicroService.DTOs.Request.v1
{
    public class MedilinkTransferRequest
    {
        public string PaymentMode { get; set; } = string.Empty;
        public string BranchCode { get; set; } = string.Empty;
        public string ReferenceNo { get; set; } = string.Empty;
        public string AccountType { get; set; } = string.Empty;
        public string? CompanyId { get; set; }
        public decimal Amount { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public string SenderAccount { get; set; } = string.Empty;
        public string RecipientName { get; set; } = string.Empty;
        public string RecipientAccount { get; set; } = string.Empty;
        public string RecipientBankCode { get; set; } = string.Empty;
        public string RecipientBankName { get; set; } = string.Empty;
        public string? RecipientAddress { get; set; }
        public string? RecipientMobile { get; set; }
        public string IdentityProof { get; set; } = string.Empty;
        public string? Remarks { get; set; }
        public int EncodedBy { get; set; }
    }

    public class MedilinkApprovalRequest
    {
        public string ReferenceNo { get; set; } = string.Empty;
        public int UserId { get; set; }
        public string? Remark { get; set; }
    }
}