using System.ComponentModel.DataAnnotations;

namespace Bit.Api.Auth.Models.Request.Accounts;

#nullable enable

public class UpdateCultureRequestModel
{
    /// <summary>
    /// The language the user selected in a client, or the browser/OS language the client resolved when the user
    /// has not picked one, e.g. <c>"es"</c> or <c>"pt-BR"</c>. Must be one of the supported cultures.
    /// </summary>
    [Required]
    [StringLength(35)]
    public required string Culture { get; set; }
}
