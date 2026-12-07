#nullable enable
namespace Bit.Core.Platform.Mail.Mailer;

public interface IMailRenderer
{
    Task<(string html, string txt)> RenderAsync(BaseMailView model);

    /// <summary>
    /// Renders the localized template for <paramref name="culture"/> when one exists, otherwise the default template.
    /// </summary>
    Task<(string html, string txt)> RenderAsync(BaseMailView model, string? culture);
}
