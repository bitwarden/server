namespace Bit.Services.Pam.Governance.Models;

/// <summary>How the access rules apply to one item across the collections it sits in.</summary>
public enum ItemGating
{
    /// <summary>In no shared collection, so left out of the governance figures.</summary>
    NotCounted,

    /// <summary>No collection is governed.</summary>
    Ungated,

    /// <summary>Every collection is governed.</summary>
    Gated,

    /// <summary>Some collections are governed and some are not.</summary>
    Gapped,
}
