// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.ComponentModel.DataAnnotations;
using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;

namespace Bit.Api.Vault.Models.Request;

public class FolderRequestModel
{
    [Required]
    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string Name { get; set; }

    private string _icon;

    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            HasIconUpdate = true;
        }
    }

    internal bool HasIconUpdate { get; private set; }

    public Folder ToFolder(Guid userId)
    {
        return ToFolder(new Folder
        {
            UserId = userId
        });
    }

    public virtual Folder ToFolder(Folder existingFolder)
    {
        existingFolder.Name = Name;
        if (HasIconUpdate)
        {
            existingFolder.Icon = Icon;
        }
        return existingFolder;
    }
}

public class FolderBulkDeleteRequestModel
{
    [Required]
    public required IEnumerable<Guid> Ids { get; set; }
}

public class FolderWithIdRequestModel : FolderRequestModel
{
    public Guid? Id { get; set; }

    public override Folder ToFolder(Folder existingFolder)
    {
        existingFolder.Id = Id ?? Guid.Empty;
        return base.ToFolder(existingFolder);
    }
}
