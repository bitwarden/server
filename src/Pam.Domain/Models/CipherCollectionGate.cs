namespace Bit.Pam.Models;

/// <summary>
/// One collection a cipher is in, and whether an enabled access rule of the organization gates it.
/// </summary>
public class CipherCollectionGate
{
    public Guid CollectionId { get; set; }
    public bool HasEnabledAccessRule { get; set; }
}
