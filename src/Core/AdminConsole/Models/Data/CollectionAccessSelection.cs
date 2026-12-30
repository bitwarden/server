using Bit.Core.Entities;

namespace Bit.Core.Models.Data;

/// <summary>
/// Represents a user's or group's access to a collection, including their permission level.
/// </summary>
public class CollectionAccessSelection
{
    /// <summary>
    /// The ID of the user (<see cref="Bit.Core.Entities.OrganizationUser"/>) or group
    /// (<see cref="Bit.Core.AdminConsole.Entities.Group"/>) being granted access.
    /// This is ambiguous without further context.
    /// </summary>
    public Guid Id { get; set; }
    /// <summary>
    /// If true, the user or group can view items in the collection but cannot create, edit, or delete them.
    /// </summary>
    public bool ReadOnly { get; set; }
    /// <summary>
    /// If true, the user or group cannot see password and TOTP fields for items in the collection.
    /// </summary>
    public bool HidePasswords { get; set; }
    /// <summary>
    /// If true, the user or group can manage the collection itself — including renaming it,
    /// deleting it, and assigning access for other users and groups.
    /// </summary>
    public bool Manage { get; set; }

    /// <summary>
    /// Manage is mutually exclusive with ReadOnly and HidePasswords.
    /// </summary>
    public bool Valid() => !(Manage && (ReadOnly || HidePasswords));

    public CollectionAccessSelection() { }

    public CollectionAccessSelection(CollectionGroup collectionGroup)
    {
        Id = collectionGroup.GroupId;
        HidePasswords = collectionGroup.HidePasswords;
        ReadOnly = collectionGroup.ReadOnly;
        Manage = collectionGroup.Manage;
    }

    public CollectionAccessSelection(CollectionUser collectionUser)
    {
        Id = collectionUser.OrganizationUserId;
        HidePasswords = collectionUser.HidePasswords;
        ReadOnly = collectionUser.ReadOnly;
        Manage = collectionUser.Manage;
    }
}
