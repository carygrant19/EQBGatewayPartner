namespace PortalMicroservice.DTOs.External.v1
{
    public class InstapayFundTransferRequest
    {
        public string TraceNo { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string SenderAccountNo { get; set; } = string.Empty;
        public string SenderAccountType { get; set; } = string.Empty;
        public string? SenderBirthDate { get; set; }
        public string? SenderBirthPlace { get; set; }
        public string? SenderBirthCountry { get; set; }
        public string ReceiverName { get; set; } = string.Empty;
        public string ReceiverBankCode { get; set; } = string.Empty;
        public string ReceiverAccountNo { get; set; } = string.Empty;
        public string ReceiverMobileNo { get; set; } = string.Empty;
        public string Amount { get; set; } = string.Empty;
    }
}
