using Bit.Core.Platform.Mail.Mailer;

namespace Bit.Core.Test.Platform.Mailer.TestMail;

public class TestMailView : BaseMailView
{
    public required string Name { get; init; }
}

public class TestMail : BaseMail<TestMailView>
{
    public override string Subject { get; set; } = "Test Email";
}

public class TestLocalizedMail : BaseMail<TestMailView>
{
    public override string Subject { get; set; } = "Test Email";

    public override IReadOnlyDictionary<string, string> LocalizedSubjects { get; } = new Dictionary<string, string>
    {
        ["es"] = "Correo de prueba",
        ["es-MX"] = "Correo de prueba (México)",
    };
}
