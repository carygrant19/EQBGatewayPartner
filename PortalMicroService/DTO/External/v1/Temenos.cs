namespace PortalMicroservice.DTOs.External.v1
{
    public class TemenosFundTransferRequest
    {
        public string TransactionType { get; set; } = string.Empty;
        public string DebitValueDate { get; set; } = string.Empty;
        public string CreditValueDate { get; set; } = string.Empty;
        public string Amount { get; set; } = string.Empty;
        public string DebitAccountNumber { get; set; } = string.Empty;
        public string DebitCurrency { get; set; } = "PHP";
        public string CreditAccountNumber { get; set; } = string.Empty;
        public string CreditCurrency { get; set; } = "PHP";
        public string ReferenceNo { get; set; } = string.Empty;
    }

    public class TemenosFundTransferData
    {
        public string? TransactionId { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Status { get; set; }
        public decimal Amount { get; set; }
        public string? DebitCurrency { get; set; }
        public string? Creditcurrency { get; set; }
        public DateTime ProcessedAt { get; set; }
    }
}
