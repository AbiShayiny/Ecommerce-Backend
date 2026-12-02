using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Buyer;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UpdateBuyerProfileRequest
{
    [Required]
    [StringLength(200)]
    public string FullName
    {
        get;
        init => field = value?.Trim() ?? string.Empty;
    } = string.Empty;

    [Required]
    [StringLength(32)]
    [Phone]
    public string Phone
    {
        get;
        init => field = value?.Trim() ?? string.Empty;
    } = string.Empty;

    [Required]
    [StringLength(500)]
    public string Address
    {
        get;
        init => field = value?.Trim() ?? string.Empty;
    } = string.Empty;

    [Required]
    [StringLength(100)]
    public string District
    {
        get;
        init => field = value?.Trim() ?? string.Empty;
    } = string.Empty;
}
