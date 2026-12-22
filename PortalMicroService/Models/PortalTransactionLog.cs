using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PortalMicroService.Models.v1
{
    [Table("transaction_log", Schema = "dbo")]
    public class PortalTransactionLog
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public long Id { get; set; }

        [MaxLength(50)]
        public string? Module { get; set; }

        [Required]
        [MaxLength(100)]
        public string UniqueIdentifier { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string ReferenceNo { get; set; } = string.Empty;

        [Required]
        [MaxLength(500)]
        public string Url { get; set; } = string.Empty;

        [Required]
        [Column(TypeName = "text")]
        public string Request { get; set; } = string.Empty;

        [Column(TypeName = "text")]
        public string? RequestHeader { get; set; }

        [Required]
        public DateTime RequestDate { get; set; }

        [Column(TypeName = "text")]
        public string? Response { get; set; }

        [MaxLength(50)]
        public string? ResponseCode { get; set; }

        public DateTime? ResponseDate { get; set; }
    }
}