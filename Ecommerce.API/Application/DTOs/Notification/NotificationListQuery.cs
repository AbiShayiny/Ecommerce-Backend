using System.ComponentModel.DataAnnotations;

namespace Ecommerce_Backend.Application.DTOs.Notification;

public sealed class NotificationListQuery
{
    [Range(1, 100)]
    public int PageSize { get; set; } = 20;

    [Required]
    [RegularExpression("all|unread|read")]
    public string Read { get; set; } = "all";

    public bool BiddingOnly { get; set; }

    [DisplayFormat(ConvertEmptyStringToNull = false)]
    [StringLength(512, MinimumLength = 1)]
    public string? Cursor { get; set; }
}
