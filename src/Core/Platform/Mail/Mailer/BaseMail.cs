namespace Bit.Core.Platform.Mail.Mailer;

#nullable enable

/// <summary>
/// BaseMail describes a model for emails. It contains metadata about the email such as recipients,
/// subject, and an optional category for processing at the upstream email delivery service.
///
/// Each BaseMail must have a view model that inherits from BaseMailView. The view model is used to
/// generate the text part and HTML body.
/// </summary>
public abstract class BaseMail<TView> where TView : BaseMailView
{
    /// <summary>
    /// Email recipients.
    /// </summary>
    public required IEnumerable<string> ToEmails { get; set; }

    /// <summary>
    /// Reply-To header; omitted when null.
    /// </summary>
    public string? ReplyToAddress { get; set; }

    /// <summary>
    /// The subject of the email.
    /// </summary>
    public abstract string Subject { get; set; }

    /// <summary>
    /// An optional category for processing at the upstream email delivery service.
    /// </summary>
    public string? Category { get; }

    /// <summary>
    /// Allows you to override and ignore the suppression list for this email.
    ///
    /// Warning: This should be used with caution, valid reasons are primarily account recovery, email OTP.
    /// </summary>
    public virtual bool IgnoreSuppressList { get; } = false;

    /// <summary>
    /// View model for the email body.
    /// </summary>
    public required TView View { get; set; }

    /// <summary>
    /// Optional culture of the recipient (for example <c>User.Culture</c>, such as <c>"es-ES"</c>).
    /// When set, the renderer looks for a localized template (<c>{View}.es-ES.html.hbs</c>, then
    /// <c>{View}.es.html.hbs</c>) and <see cref="LocalizedSubjects"/> is used for the subject. When null,
    /// or when no localized variant exists, the default (English) template and <see cref="Subject"/> are used.
    /// </summary>
    public string? Culture { get; set; }

    /// <summary>
    /// Translated subjects keyed by culture name (for example <c>"es"</c> or <c>"es-ES"</c>).
    /// The most specific match for <see cref="Culture"/> wins; otherwise <see cref="Subject"/> is used.
    /// </summary>
    public virtual IReadOnlyDictionary<string, string> LocalizedSubjects { get; } =
        new Dictionary<string, string>();

    /// <summary>
    /// Resolves the subject for <see cref="Culture"/>, falling back to <see cref="Subject"/>.
    /// </summary>
    public string GetLocalizedSubject()
    {
        foreach (var candidate in MailCulture.GetCandidates(Culture))
        {
            foreach (var (key, value) in LocalizedSubjects)
            {
                if (string.Equals(key, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }
            }
        }

        return Subject;
    }
}

/// <summary>
/// Each MailView consists of two body parts: a text part and an HTML part and the filename must be
/// relative to the viewmodel and match the following pattern:
/// - `{ClassName}.html.hbs` for the HTML part
/// - `{ClassName}.text.hbs` for the text part
/// </summary>
public abstract class BaseMailView
{
    /// <summary>
    /// Current year.
    /// </summary>
    public string CurrentYear => DateTime.UtcNow.Year.ToString();
}
