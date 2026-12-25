// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Buffers;
using System.Text;
using System.Text.Json;
using Bit.Core.Entities;
using Bit.Core.Utilities;
using Bit.Core.Vault.Models.Data;

namespace Bit.Core.Vault.Entities;

public class Cipher : ITableObject<Guid>, ICloneable
{
    private const string _blobFormatVersionKey = "format_version";

    /// <summary>
    /// Every way JSON text can spell <see cref="_blobFormatVersionKey"/> as a property name: the literal, or the
    /// literal with one or more characters written as a <c>\u00XX</c> escape. Its characters are all in the
    /// ASCII range 0x5F-0x76, so an escaped spelling always contains <c>\u005</c>, <c>\u006</c> or <c>\u007</c>.
    /// </summary>
    private static readonly SearchValues<string> _blobFormatVersionKeySpellings = SearchValues.Create(
        [_blobFormatVersionKey, @"\u005", @"\u006", @"\u007"], StringComparison.Ordinal);

    private Dictionary<string, CipherAttachment.MetaData> _attachmentData;

    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public Guid? OrganizationId { get; set; }
    public Enums.CipherType Type { get; set; }
    public string Data { get; set; }
    public string Favorites { get; set; }
    public string Folders { get; set; }
    public string Attachments { get; set; }
    public DateTime CreationDate { get; set; } = DateTime.UtcNow;
    public DateTime RevisionDate { get; set; } = DateTime.UtcNow;
    public DateTime? DeletedDate { get; set; }
    public Enums.CipherRepromptType? Reprompt { get; set; }
    public string Key { get; set; }
    public string Archives { get; set; }

    public void SetNewId()
    {
        Id = CoreHelpers.GenerateComb();
    }

    public bool IsDataBlobEncrypted()
    {
        // Blob-encrypted data is a JSON object carrying a top-level "format_version"
        // key; legacy field-level CipherData JSON never contains it.
        if (string.IsNullOrWhiteSpace(Data))
        {
            return false;
        }

        // This runs for every cipher of a sync or list response, nearly always on legacy data. Text that
        // holds no spelling of the key cannot have a property with that name, so skip tokenizing it.
        if (!Data.AsSpan().ContainsAny(_blobFormatVersionKeySpellings))
        {
            return false;
        }

        return HasTopLevelProperty(_blobFormatVersionKey);
    }

    private bool HasTopLevelProperty(string propertyName)
    {
        var utf8 = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(Data.Length));
        var length = 0;

        try
        {
            length = Encoding.UTF8.GetBytes(Data, utf8);
            var reader = new Utf8JsonReader(utf8.AsSpan(0, length));

            // Probe only the top-level properties rather than materializing the whole document.
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals(propertyName))
                {
                    return true;
                }

                reader.Skip();
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
        finally
        {
            // Same hygiene as System.Text.Json: do not leave request or vault data in the shared pool.
            utf8.AsSpan(0, length).Clear();
            ArrayPool<byte>.Shared.Return(utf8);
        }
    }

    public Dictionary<string, CipherAttachment.MetaData> GetAttachments()
    {
        if (string.IsNullOrWhiteSpace(Attachments))
        {
            return null;
        }

        if (_attachmentData != null)
        {
            return _attachmentData;
        }

        try
        {
            _attachmentData = JsonSerializer.Deserialize<Dictionary<string, CipherAttachment.MetaData>>(Attachments);
            foreach (var kvp in _attachmentData)
            {
                kvp.Value.AttachmentId = kvp.Key;
                if (kvp.Value.TempMetadata != null)
                {
                    kvp.Value.TempMetadata.AttachmentId = kvp.Key;
                }
            }
            return _attachmentData;
        }
        catch
        {
            return null;
        }
    }

    public void SetAttachments(Dictionary<string, CipherAttachment.MetaData> data)
    {
        if (data == null || data.Count == 0)
        {
            _attachmentData = null;
            Attachments = null;
            return;
        }

        _attachmentData = data;
        Attachments = JsonSerializer.Serialize(_attachmentData);
    }

    public void AddAttachment(string id, CipherAttachment.MetaData data)
    {
        var attachments = GetAttachments();
        if (attachments == null)
        {
            attachments = new Dictionary<string, CipherAttachment.MetaData>();
        }

        attachments.Add(id, data);
        SetAttachments(attachments);
    }

    public void DeleteAttachment(string id)
    {
        var attachments = GetAttachments();
        if (!attachments?.ContainsKey(id) ?? true)
        {
            return;
        }

        attachments.Remove(id);
        SetAttachments(attachments);
    }

    public bool ContainsAttachment(string id)
    {
        var attachments = GetAttachments();
        return attachments?.ContainsKey(id) ?? false;
    }

    object ICloneable.Clone() => Clone();
    public Cipher Clone()
    {
        var clone = CoreHelpers.CloneObject(this);
        clone.CreationDate = CreationDate;
        clone.RevisionDate = RevisionDate;

        return clone;
    }
}
