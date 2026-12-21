using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PortalMicroService.Models.v1
{
    [Table("transaction_mdl", Schema = "dbo")]
    public class MedilinkTransaction
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        [Required]
        [MaxLength(50)]
        public string Type { get; set; } = string.Empty; // INSTAPAY, PESONET, EQB

        [Required]
        [MaxLength(20)]
        public string BranchCode { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string ReferenceNo { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string AccountType { get; set; } = string.Empty;

        [MaxLength(50)]
        public string? CompanyId { get; set; }

        [Required]
        [Column(TypeName = "decimal(18, 2)")]
        public decimal Amount { get; set; }

        [Required]
        [MaxLength(100)]
        public string SenderName { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string SenderAccount { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string RecipientName { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string RecipientAccount { get; set; } = string.Empty;

        [Required]
        [MaxLength(10)]
        public string RecipientBankCode { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string RecipientBankName { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? RecipientAddress { get; set; }

        [MaxLength(20)]
        public string? RecipientMobile { get; set; }

        [Required]
        [MaxLength(100)]
        public string IdentityProof { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Remarks { get; set; }

        [Required]
        public int EncodedBy { get; set; }

        [Required]
        public DateTime EncodedDate { get; set; }

        public DateTime? ProcessedDate { get; set; }

        [MaxLength(50)]
        public string? TraceNo { get; set; }

        [MaxLength(50)]
        public string? Status { get; set; }

        // Debit Details (Temenos)
        [MaxLength(50)]
        public string? DebitUID { get; set; }

        [MaxLength(10)]
        public string? DebitStatus { get; set; }

        [MaxLength(500)]
        public string? DebitStatusMessage { get; set; }

        [MaxLength(50)]
        public string? DebitRefNo { get; set; }

        public int? DebitReversed { get; set; }

        // Credit Details (Temenos / InstaPay / PESONet)
        [MaxLength(50)]
        public string? CreditUID { get; set; }

        [MaxLength(10)]
        public string? CreditStatus { get; set; }

        [MaxLength(500)]
        public string? CreditStatusMessage { get; set; }

        [MaxLength(50)]
        public string? CreditRefNo { get; set; }

        // Service Charge Details
        [MaxLength(50)]
        public string? SChargeUID { get; set; }

        [MaxLength(10)]
        public string? SChargeStatus { get; set; }

        [MaxLength(500)]
        public string? SChargeStatusMessage { get; set; }

        [MaxLength(50)]
        public string? SChargeRefNo { get; set; }

        public int? SChargeReversed { get; set; }

        // Service Fee Details
        [MaxLength(50)]
        public string? SFeeUID { get; set; }

        [MaxLength(10)]
        public string? SFeeStatus { get; set; }

        [MaxLength(500)]
        public string? SFeeStatusMessage { get; set; }

        [MaxLength(50)]
        public string? SFeeRefNo { get; set; }

        public int? SFeeReversed { get; set; }

        // Timestamps & Performance
        public DateTime? TransactionStart { get; set; }

        public DateTime? TransactionEnd { get; set; }

        [Column(TypeName = "decimal(18, 2)")]
        public decimal? TransactionTime { get; set; }

        public DateTime? UpdateDate { get; set; }
    }
}