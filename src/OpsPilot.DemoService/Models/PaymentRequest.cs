using System.ComponentModel.DataAnnotations;

namespace OpsPilot.DemoService.Models;

public sealed class PaymentRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string CustomerId { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "1000000")]
    public decimal Amount { get; set; }
}