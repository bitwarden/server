using System.Text.Json;
using Bit.Core.Utilities;

namespace Bit.Core.Models.Data;

/// <summary>
/// The before and after values of an event such as "changed seats from X to Y", stored in
/// <see cref="IEvent.Details"/>. Only raw values belong here because clients localize the text.
/// </summary>
public record EventChangeDetails(object From, object To)
{
    public string Serialize() => JsonSerializer.Serialize(this, JsonHelpers.CamelCase);
}
