using Bit.Setup;
using NSubstitute;
using YamlDotNet.RepresentationModel;

namespace Setup.Test;

public class RabbitMqTests : IDisposable
{
    private static readonly string[] _eventServices = ["admin", "api", "identity", "sso", "scim", "events"];
    private static readonly string[] _otherServices = ["web", "attachments", "icons", "notifications", "nginx"];

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
    private readonly Context _context;

    public RabbitMqTests()
    {
        var app = Substitute.For<Application>();
        app.RootDirectory.Returns(_dir.FullName);
        _context = new Context
        {
            App = app,
            Quiet = true,
            Parameters = new Dictionary<string, string>(),
        };
        _context.Config.EnableScim = true;
    }

    public void Dispose() => _dir.Delete(true);

    private string ComposePath => Path.Combine(_dir.FullName, "docker", "docker-compose.yml");
    private string RabbitMqEnvPath => Path.Combine(_dir.FullName, "env", "rabbitmq.override.env");

    [Fact]
    public void Disabled_ByDefault()
    {
        Assert.False(new Configuration().EnableRabbitMq);
    }

    [Fact]
    public void Disabled_RendersNoBrokerAndNoEnvFile()
    {
        Install();

        Assert.DoesNotContain("rabbitmq", File.ReadAllText(ComposePath), StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(RabbitMqEnvPath));
    }

    [Fact]
    public void Disabled_AdminKeepsShortFormMssqlDependency()
    {
        Install();

        var dependsOn = Services()["admin"]["depends_on"];
        Assert.IsType<YamlSequenceNode>(dependsOn);
        Assert.Equal("mssql", ((YamlScalarNode)((YamlSequenceNode)dependsOn).Children.Single()).Value);
    }

    [Fact]
    public void Enabled_AddsBrokerOnInternalNetworkWithNoPorts()
    {
        _context.Config.EnableRabbitMq = true;
        Install();

        var broker = Services()["rabbitmq"];
        Assert.Equal("ghcr.io/bitwarden/rabbitmq:latest", Scalar(broker["image"]));
        Assert.Equal("rabbitmq", Scalar(broker["hostname"]));
        Assert.False(broker.Children.ContainsKey("ports"));
        Assert.False(broker.Children.ContainsKey("networks"));
        Assert.Contains("../rabbitmq/data:/var/lib/rabbitmq", Sequence(broker["volumes"]));
        Assert.Equal(["../env/uid.env", "../env/rabbitmq.override.env"], Sequence(broker["env_file"]));
    }

    [Fact]
    public void Enabled_WiresOnlyTheEventServices()
    {
        _context.Config.EnableRabbitMq = true;
        Install();

        var services = Services();
        foreach (var name in _eventServices.Where(n => n != "admin"))
        {
            var service = services[name];
            Assert.Contains("../env/rabbitmq.override.env", Sequence(service["env_file"]));
            var rabbitMq = (YamlMappingNode)((YamlMappingNode)service["depends_on"])["rabbitmq"];
            Assert.Equal("service_healthy", Scalar(rabbitMq["condition"]));
        }

        Assert.Contains("../env/rabbitmq.override.env", Sequence(services["admin"]["env_file"]));

        foreach (var name in _otherServices)
        {
            var service = services[name];
            if (service.Children.ContainsKey("env_file"))
            {
                Assert.DoesNotContain("../env/rabbitmq.override.env", Sequence(service["env_file"]));
            }
            Assert.DoesNotContain("rabbitmq", service.ToString());
        }
    }

    [Fact]
    public void Enabled_AdminListsMssqlAndBroker()
    {
        _context.Config.EnableRabbitMq = true;
        Install();

        Assert.Equal(["mssql", "rabbitmq"], Sequence(Services()["admin"]["depends_on"]));
    }

    [Fact]
    public void Enabled_WithoutBuiltInMsSql_AdminDependsOnlyOnBroker()
    {
        _context.Config.EnableRabbitMq = true;
        _context.Config.EnableBuiltInMsSql = false;
        Install();

        Assert.Equal(["rabbitmq"], Sequence(Services()["admin"]["depends_on"]));
    }

    [Fact]
    public void DisabledWithoutBuiltInMsSql_AdminHasNoDependencies()
    {
        _context.Config.EnableBuiltInMsSql = false;
        Install();

        Assert.False(Services()["admin"].Children.ContainsKey("depends_on"));
    }

    [Fact]
    public void Enabled_DatabaseDockerVolume_DoesNotMoveBrokerData()
    {
        _context.Config.EnableRabbitMq = true;
        _context.HostOS = "mac";
        Install();

        Assert.True(_context.Config.DatabaseDockerVolume);
        Assert.Equal(["../rabbitmq/data:/var/lib/rabbitmq"], Sequence(Services()["rabbitmq"]["volumes"]));
        Assert.Equal(["mssql_data"], ((YamlMappingNode)Root()["volumes"]).Children.Keys.Select(Scalar));
    }

    [Fact]
    public void Enabled_GeneratesMatchingCredentials()
    {
        _context.Config.EnableRabbitMq = true;
        Install();

        var env = ReadEnv(RabbitMqEnvPath);
        Assert.Equal(32, env["RABBITMQ_DEFAULT_PASS"].Length);
        Assert.Equal(env["RABBITMQ_DEFAULT_PASS"], env["globalSettings__eventLogging__rabbitMq__password"]);
        Assert.Equal(env["RABBITMQ_DEFAULT_USER"], env["globalSettings__eventLogging__rabbitMq__username"]);
        Assert.Equal("rabbitmq", env["globalSettings__eventLogging__rabbitMq__hostName"]);
        Assert.Equal("bitwarden-events", env["globalSettings__eventLogging__rabbitMq__eventExchangeName"]);
        Assert.Equal("bitwarden-integrations", env["globalSettings__eventLogging__rabbitMq__integrationExchangeName"]);
    }

    [Fact]
    public void Enabled_DoesNotChangeGlobalOverrideEnv()
    {
        Install();
        var before = ReadEnv(Path.Combine(_dir.FullName, "env", "global.override.env")).Keys;

        _context.Config.EnableRabbitMq = true;
        Update();

        var after = ReadEnv(Path.Combine(_dir.FullName, "env", "global.override.env")).Keys;
        Assert.Equal(before.Order(), after.Order());
        Assert.DoesNotContain(after, k => k.Contains("rabbitMq", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Update_KeepsCredentials()
    {
        _context.Config.EnableRabbitMq = true;
        Install();
        var password = ReadEnv(RabbitMqEnvPath)["RABBITMQ_DEFAULT_PASS"];

        Update();

        Assert.Equal(password, ReadEnv(RabbitMqEnvPath)["RABBITMQ_DEFAULT_PASS"]);
        Assert.Equal(password, ReadEnv(RabbitMqEnvPath)["globalSettings__eventLogging__rabbitMq__password"]);
    }

    [Fact]
    public void EnableOnExistingInstall_GeneratesCredentials()
    {
        Install();
        Assert.False(File.Exists(RabbitMqEnvPath));

        _context.Config.EnableRabbitMq = true;
        Update();

        Assert.Equal(32, ReadEnv(RabbitMqEnvPath)["RABBITMQ_DEFAULT_PASS"].Length);
        Assert.True(Services().ContainsKey("rabbitmq"));
    }

    [Fact]
    public void DisableThenEnable_KeepsCredentialsAndRemovesWiring()
    {
        _context.Config.EnableRabbitMq = true;
        Install();
        var password = ReadEnv(RabbitMqEnvPath)["RABBITMQ_DEFAULT_PASS"];

        _context.Config.EnableRabbitMq = false;
        Update();
        Assert.DoesNotContain("rabbitmq", File.ReadAllText(ComposePath), StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(RabbitMqEnvPath));

        _context.Config.EnableRabbitMq = true;
        Update();
        Assert.Equal(password, ReadEnv(RabbitMqEnvPath)["RABBITMQ_DEFAULT_PASS"]);
    }

    private void Install()
    {
        new EnvironmentFileBuilder(_context).BuildForInstaller();
        new DockerComposeBuilder(_context).BuildForInstaller();
    }

    private void Update()
    {
        new EnvironmentFileBuilder(_context).BuildForUpdater();
        new DockerComposeBuilder(_context).BuildForUpdater();
    }

    private YamlMappingNode Root()
    {
        var yaml = new YamlStream();
        using var reader = new StreamReader(ComposePath);
        yaml.Load(reader);
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private Dictionary<string, YamlMappingNode> Services() =>
        ((YamlMappingNode)Root()["services"]).Children
            .ToDictionary(kv => Scalar(kv.Key), kv => (YamlMappingNode)kv.Value);

    private static string Scalar(YamlNode node) => ((YamlScalarNode)node).Value!;

    private static string[] Sequence(YamlNode node) =>
        ((YamlSequenceNode)node).Children.Select(Scalar).ToArray();

    private static Dictionary<string, string> ReadEnv(string path) =>
        File.ReadAllLines(path)
            .Where(l => l.Contains('='))
            .Select(l => l.Split('=', 2))
            .ToDictionary(p => p[0], p => p[1]);
}
