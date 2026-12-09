#nullable enable
using System.ComponentModel.DataAnnotations;
using Bit.Core.Auth.Attributes;
using Bit.Core.Utilities;

namespace Bit.Core.Auth.Models.Api.Request.Accounts;

public class RegisterSendVerificationEmailRequestModel
{
    [StringLength(50)] public string? Name { get; set; }
    [StrictEmailAddress]
    [StringLength(256)]
    public required string Email { get; set; }
    public bool ReceiveMarketingEmails { get; set; }
    [MarketingInitiativeValidation]
    public string? FromMarketing { get; set; }

    public RegisterStartOpenOrgInviteRequestModel? OpenOrgInvite { get; set; }

    /// <summary>
    /// Optional language the client is displayed in (e.g. "es"), used to send the verification email in it.
    /// Falls back to the Accept-Language header. Unsupported values are ignored.
    /// </summary>
    [StringLength(35)]
    public string? Culture { get; set; }
}
