namespace PortalMicroservice.DTOs.External.v1
{
    public class PesonetFundTransferRequest
    {
        public decimal Amount { get; set; }
        public string SenderName { get; set; } = string.Empty;
        public string SenderAccountNo { get; set; } = string.Empty;
        public string ReceiverName { get; set; } = string.Empty;
        public string ReceiverAddress { get; set; } = string.Empty;
        public string ReceiverAccountNo { get; set; } = string.Empty;
        public string Bicfi { get; set; } = string.Empty;
    }
}
