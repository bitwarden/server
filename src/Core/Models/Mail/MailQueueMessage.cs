// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Text.Json.Serialization;
using Bit.Core.Utilities;

namespace Bit.Core.Models.Mail;

public class MailQueueMessage : IMailQueueMessage
{
    public string Subject { get; set; }
    public IEnumerable<string> ToEmails { get; set; }
    public IEnumerable<string> BccEmails { get; set; }
    public string Category { get; set; }
    public string TemplateName { get; set; }

    [JsonConverter(typeof(HandlebarsObjectJsonConverter))]
    public object Model { get; set; }

    /// <summary>
    /// Language used to pick a localized template (e.g. "es"); null renders the default template.
    /// </summary>
    public string Culture { get; set; }

    public MailQueueMessage() { }

    public MailQueueMessage(MailMessage message, string templateName, object model)
    {
        Subject = message.Subject;
        ToEmails = message.ToEmails;
        BccEmails = message.BccEmails;
        Category = string.IsNullOrEmpty(message.Category) ? templateName : message.Category;
        TemplateName = templateName;
        Model = model;
    }
}
