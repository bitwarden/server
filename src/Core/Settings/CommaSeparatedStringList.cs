using System.ComponentModel;
using System.Globalization;

namespace Bit.Core.Settings;

/// <summary>
/// A list setting that binds from indexed configuration keys and also from one comma-separated value.
/// </summary>
/// <remarks>
/// The configuration binder fills a <see cref="List{T}"/> only from indexed keys, for example
/// <c>globalSettings__fido2__allowedAlgorithms__0=ES256</c>. It ignores a scalar value such as
/// <c>globalSettings__fido2__allowedAlgorithms=ES256,RS256</c> and leaves the list <c>null</c>. Use this type when a
/// <c>null</c> list changes security behavior, so that both forms give the same list. The binder uses
/// <see cref="CommaSeparatedStringListConverter"/> for a scalar value. It removes empty entries and the spaces
/// around each entry.
/// </remarks>
[TypeConverter(typeof(CommaSeparatedStringListConverter))]
public class CommaSeparatedStringList : List<string>
{
    public CommaSeparatedStringList()
    {
    }

    public CommaSeparatedStringList(IEnumerable<string> values) : base(values)
    {
    }

    public static CommaSeparatedStringList Parse(string value) =>
        new(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

/// <summary>
/// Converts one comma-separated configuration value to a <see cref="CommaSeparatedStringList"/>.
/// </summary>
public class CommaSeparatedStringListConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string text ? CommaSeparatedStringList.Parse(text) : base.ConvertFrom(context, culture, value);
}
