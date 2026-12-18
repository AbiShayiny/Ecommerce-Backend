using System.Text.Json.Serialization;

namespace Ecommerce_Backend.Application.DTOs.Admin;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UpdateAdminProfileRequest
{
    private string? _phoneNumber;

    public string? PhoneNumber
    {
        get => _phoneNumber;
        init
        {
            _phoneNumber = value?.Trim();
            PhoneNumberWasProvided = true;
        }
    }

    [JsonIgnore]
    public bool PhoneNumberWasProvided { get; private set; }
}
