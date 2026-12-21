using System.ComponentModel.DataAnnotations;

namespace Bit.Api.AdminConsole.Public.Models;

public abstract class SharedFolderBaseModel
{
    /// <summary>
    /// External identifier for reference or linking this shared folder to another system.
    /// </summary>
    /// <example>external_id_123456</example>
    [StringLength(300)]
    public string? ExternalId { get; set; }
}
