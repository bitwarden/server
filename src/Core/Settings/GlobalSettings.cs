// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Globalization;

using Bit.Core.Auth.Settings;
using Fido2NetLib.Objects;

namespace Bit.Core.Settings;

public class GlobalSettings : IGlobalSettings
{
    public const int DefaultOrganizationInviteReminderBatchSize = 500;
    public const int DefaultOrganizationInviteReminderIntervalHours = 120; // 5 days

    private string _mailTemplateDirectory;
    private string _licenseDirectory;

    public GlobalSettings()
    {
        BaseServiceUri = new BaseServiceUriSettings(this);
        Attachment = new FileStorageSettings(this, "attachments", "attachments");
        Send = new FileStorageSettings(this, "attachments/send", "attachments/send");
        OrganizationReport = new FileStorageSettings(this, "attachments/reports", "attachments/reports");
        DataProtection = new DataProtectionSettings(this);
    }

    public bool SelfHosted { get; set; }
    public bool LiteDeployment { get; set; }
    public virtual string KnownProxies { get; set; }
    public virtual string KnownNetworks { get; set; }
    public virtual string SiteName { get; set; }
    public virtual string ProjectName { get; set; }
    public virtual string LicenseDirectory
    {
        get => BuildDirectory(_licenseDirectory, "/core/licenses");
        set => _licenseDirectory = value;
    }
    public virtual string MailTemplateDirectory
    {
        get => BuildDirectory(_mailTemplateDirectory, "/mail-templates");
        set => _mailTemplateDirectory = value;
    }
    public string LicenseCertificatePassword { get; set; }
    public string LicenseCertificatePath { get; set; }
    public virtual string PushRelayBaseUri { get; set; }
    public virtual string InternalIdentityKey { get; set; }
    /// <summary>
    /// The secret of the internal cohort assignment sync's clients (<c>cohorts.{service}</c>): internal clients that
    /// run the Admin Portal's bulk cohort assignment upload with a client-credentials token for
    /// <c>internal.cohort-assignment-sync</c>. Unset, the clients don't exist and the sync answers <c>404</c>. Never
    /// logged.
    /// </summary>
    public virtual string CohortAssignmentSyncClientSecret { get; set; }
    /// <summary>
    /// The local port of the internal listener the cohort assignment sync answers on, and on no other. It must be an
    /// additional Kestrel endpoint (an <c>ASPNETCORE_URLS</c> entry or <c>Kestrel:Endpoints</c>), different from
    /// the public port, that only the install's own network reaches and the proxy never forwards to. Unset, the
    /// cohort assignment sync answers <c>404</c>.
    /// </summary>
    public virtual int? CohortAssignmentSyncPort { get; set; }
    public virtual string OidcIdentityClientKey { get; set; }
    public virtual string HibpApiKey { get; set; }
    public virtual bool DisableUserRegistration { get; set; }
    public virtual int SalesAssistedRegistrationTokenLifetimeDays { get; set; } = 5;
    public virtual int RegistrationEmailVerificationTokenLifetimeMinutes { get; set; } = 15;
    public virtual bool SuppressOnboardingInterstitials { get; set; }
    public virtual bool DisableEmailNewDevice { get; set; }
    public virtual bool EnableNewDeviceVerification { get; set; }
    public virtual bool EnableCloudCommunication { get; set; } = false;
    /// <summary>
    /// Lifetime of organization member invite links, in hours.
    /// </summary>
    public virtual int OrganizationInviteExpirationHours { get; set; } = 120; // 5 days
    public virtual int OrganizationInviteReminderBatchSize { get; set; } = DefaultOrganizationInviteReminderBatchSize; // Set to 0 to turn off invite reminders
    /// <summary>
    /// Hours from the invite to the first reminder, and between each later reminder.
    /// 0 sends each reminder on the next job run. Negative values use the default.
    /// </summary>
    public virtual int OrganizationInviteReminderIntervalHours { get; set; } = DefaultOrganizationInviteReminderIntervalHours;
    /// <summary>
    /// Lifetime of emergency access invite links, in hours.
    /// </summary>
    public virtual int EmergencyAccessInviteExpirationHours { get; set; } = 120; // 5 days
    /// <summary>
    /// Lifetime of provider setup, provider member, and business unit conversion invite links, in hours.
    /// </summary>
    public virtual int ProviderInviteExpirationHours { get; set; } = 120; // 5 days
    public virtual int TwoFactorUserVerificationTokenLifetimeInMinutes { get; set; } = 30;
    public virtual int TwoFactorRememberTokenLifetimeInDays { get; set; } = 30;
    public virtual int DeviceLastActivityCacheTtlHours { get; set; } = 120; // 5 days
    public virtual string EventGridKey { get; set; }
    public virtual bool TestPlayIdTrackingEnabled { get; set; } = false;
    public virtual IInstallationSettings Installation { get; set; } = new InstallationSettings();
    public virtual IBaseServiceUriSettings BaseServiceUri { get; set; }
    public virtual string DatabaseProvider { get; set; }
    public virtual SqlSettings SqlServer { get; set; } = new SqlSettings();
    public virtual SqlSettings PostgreSql { get; set; } = new SqlSettings();
    public virtual SqlSettings MySql { get; set; } = new SqlSettings();
    public virtual SqlSettings Sqlite { get; set; } = new SqlSettings() { ConnectionString = "Data Source=:memory:" };
    public virtual SlackSettings Slack { get; set; } = new SlackSettings();
    public virtual TeamsSettings Teams { get; set; } = new TeamsSettings();
    public virtual EventLoggingSettings EventLogging { get; set; } = new EventLoggingSettings();
    public virtual MailSettings Mail { get; set; } = new MailSettings();
    public virtual IConnectionStringSettings Storage { get; set; } = new ConnectionStringSettings();
    public virtual AzureQueueEventSettings Events { get; set; } = new AzureQueueEventSettings();
    public virtual DistributedCacheSettings DistributedCache { get; set; } = new DistributedCacheSettings();
    public virtual NotificationsSettings Notifications { get; set; } = new NotificationsSettings();
    public virtual IFileStorageSettings Attachment { get; set; }
    public virtual FileStorageSettings Send { get; set; }
    public virtual FileStorageSettings OrganizationReport { get; set; }
    public virtual IdentityServerSettings IdentityServer { get; set; } = new IdentityServerSettings();
    /// <summary>
    /// The certificates of the SSO host. This section is not <see cref="Sso"/>.
    /// Only the SSO host reads these settings.
    /// In cloud, the SSO host must set the signing role and the encryption role, unless it is a Development host.
    /// A self-hosted or Development SSO host may leave a role not set. That role then uses the Identity certificates.
    /// </summary>
    public virtual SsoServerSettings SsoServer { get; set; } = new SsoServerSettings();
    public virtual DataProtectionSettings DataProtection { get; set; }
    public virtual NotificationHubPoolSettings NotificationHubPool { get; set; } = new();
    public virtual YubicoSettings Yubico { get; set; } = new YubicoSettings();
    public virtual DuoSettings Duo { get; set; } = new DuoSettings();
    public virtual WebAuthnSettings WebAuthn { get; set; } = new WebAuthnSettings();
    public virtual BraintreeSettings Braintree { get; set; } = new BraintreeSettings();
    public virtual ImportCiphersLimitationSettings ImportCiphersLimitation { get; set; } = new ImportCiphersLimitationSettings();
    public virtual BitPaySettings BitPay { get; set; } = new BitPaySettings();
    public virtual AmazonSettings Amazon { get; set; } = new AmazonSettings();
    public virtual AppleIapSettings AppleIap { get; set; } = new AppleIapSettings();
    public virtual ISsoSettings Sso { get; set; } = new SsoSettings();
    public virtual StripeSettings Stripe { get; set; } = new StripeSettings();
    public virtual DistributedIpRateLimitingSettings DistributedIpRateLimiting { get; set; } =
        new DistributedIpRateLimitingSettings();
    public virtual IPasswordlessAuthSettings PasswordlessAuth { get; set; } = new PasswordlessAuthSettings();
    public virtual IDomainVerificationSettings DomainVerification { get; set; } = new DomainVerificationSettings();
    public virtual ILaunchDarklySettings LaunchDarkly { get; set; } = new LaunchDarklySettings();
    public virtual string DevelopmentDirectory { get; set; }
    public virtual IWebPushSettings WebPush { get; set; } = new WebPushSettings();
    public virtual int SendAccessTokenLifetimeInMinutes { get; set; } = 5;
    public virtual bool EnableEmailVerification { get; set; }
    public virtual bool EnableOpenInviteLinkEmailVerification { get; set; } = true;
    public virtual string KdfDefaultHashKey { get; set; }
    public virtual string PricingUri { get; set; }
    public virtual string PricingApiKey { get; set; }
    public virtual Fido2Settings Fido2 { get; set; } = new Fido2Settings();
    public virtual ICommunicationSettings Communication { get; set; } = new CommunicationSettings();

    public string BuildExternalUri(string explicitValue, string name)
    {
        if (!string.IsNullOrWhiteSpace(explicitValue))
        {
            return explicitValue;
        }
        if (!SelfHosted)
        {
            return null;
        }
        return string.Format(CultureInfo.InvariantCulture, "{0}/{1}", BaseServiceUri.Vault, name);
    }

    public string BuildInternalUri(string explicitValue, string name)
    {
        if (!string.IsNullOrWhiteSpace(explicitValue))
        {
            return explicitValue;
        }
        if (!SelfHosted)
        {
            return null;
        }
        return string.Format(CultureInfo.InvariantCulture, "http://{0}:5000", name);
    }

    public string BuildDirectory(string explicitValue, string appendedPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitValue))
        {
            return explicitValue;
        }
        if (!SelfHosted)
        {
            return null;
        }
        return string.Concat("/etc/bitwarden", appendedPath);
    }

    public class BaseServiceUriSettings : IBaseServiceUriSettings
    {
        private readonly GlobalSettings _globalSettings;

        private string _api;
        private string _identity;
        private string _admin;
        private string _notifications;
        private string _sso;
        private string _scim;
        private string _fillAssistRules;
        private string _internalApi;
        private string _internalIdentity;
        private string _internalAdmin;
        private string _internalNotifications;
        private string _internalSso;
        private string _internalVault;
        private string _internalScim;
        private string _internalBilling;

        public BaseServiceUriSettings(GlobalSettings globalSettings)
        {
            _globalSettings = globalSettings;
        }

        public string CloudRegion { get; set; }
        public string Vault { get; set; }
        public string VaultWithHash => $"{Vault}/#";

        public string VaultWithHashAndSecretManagerProduct => $"{Vault}/#/sm";

        public string Api
        {
            get => _globalSettings.BuildExternalUri(_api, "api");
            set => _api = value;
        }
        public string Identity
        {
            get => _globalSettings.BuildExternalUri(_identity, "identity");
            set => _identity = value;
        }
        public string Admin
        {
            get => _globalSettings.BuildExternalUri(_admin, "admin");
            set => _admin = value;
        }
        public string Notifications
        {
            get => _globalSettings.BuildExternalUri(_notifications, "notifications");
            set => _notifications = value;
        }
        public string Sso
        {
            get => _globalSettings.BuildExternalUri(_sso, "sso");
            set => _sso = value;
        }
        public string Scim
        {
            get => _globalSettings.BuildExternalUri(_scim, "scim");
            set => _scim = value;
        }
        // Simple passthrough — not derived from the Vault URL because
        // this points to an external resource, not a Bitwarden service.
        public string FillAssistRules
        {
            get => _fillAssistRules;
            set => _fillAssistRules = value;
        }

        public string InternalNotifications
        {
            get => _globalSettings.BuildInternalUri(_internalNotifications, "notifications");
            set => _internalNotifications = value;
        }
        public string InternalAdmin
        {
            get => _globalSettings.BuildInternalUri(_internalAdmin, "admin");
            set => _internalAdmin = value;
        }
        public string InternalIdentity
        {
            get => _globalSettings.BuildInternalUri(_internalIdentity, "identity");
            set => _internalIdentity = value;
        }
        public string InternalApi
        {
            get => _globalSettings.BuildInternalUri(_internalApi, "api");
            set => _internalApi = value;
        }
        public string InternalVault
        {
            get => _globalSettings.BuildInternalUri(_internalVault, "web");
            set => _internalVault = value;
        }
        public string InternalSso
        {
            get => _globalSettings.BuildInternalUri(_internalSso, "sso");
            set => _internalSso = value;
        }
        public string InternalScim
        {
            get => _globalSettings.BuildInternalUri(_scim, "scim");
            set => _internalScim = value;
        }

        public string InternalBilling
        {
            get => _globalSettings.BuildInternalUri(_internalBilling, "billing");
            set => _internalBilling = value;
        }
    }

    public class SqlSettings
    {
        private string _connectionString;
        private string _readOnlyConnectionString;
        private string _jobSchedulerConnectionString;
        public bool SkipDatabasePreparation { get; set; }
        public bool DisableDatabaseMaintenanceJobs { get; set; }

        public int? MigrationExecutionTimeoutSeconds { get; set; }

        public string ConnectionString
        {
            get => _connectionString;
            set
            {
                // On development environment, the self-hosted overrides would not override the read-only connection string, since it is already set from the non-self-hosted connection string.
                // This causes a bug, where the read-only connection string is pointing to self-hosted database.
                if (!string.IsNullOrWhiteSpace(_readOnlyConnectionString) &&
                    _readOnlyConnectionString == _connectionString)
                {
                    _readOnlyConnectionString = null;
                }

                _connectionString = value?.Trim('"');
            }
        }

        public string ReadOnlyConnectionString
        {
            get => string.IsNullOrWhiteSpace(_readOnlyConnectionString) ?
                _connectionString : _readOnlyConnectionString;
            set => _readOnlyConnectionString = value?.Trim('"');
        }

        public string JobSchedulerConnectionString
        {
            get => _jobSchedulerConnectionString;
            set => _jobSchedulerConnectionString = value?.Trim('"');
        }
    }

    public class SlackSettings
    {
        public virtual string ApiBaseUrl { get; set; } = "https://slack.com/api";
        public virtual string ClientId { get; set; }
        public virtual string ClientSecret { get; set; }
        public virtual string Scopes { get; set; }
    }

    public class TeamsSettings
    {
        public virtual string LoginBaseUrl { get; set; } = "https://login.microsoftonline.com";
        public virtual string GraphBaseUrl { get; set; } = "https://graph.microsoft.com/v1.0";
        public virtual string ClientId { get; set; }
        public virtual string ClientSecret { get; set; }
        public virtual string Scopes { get; set; }
        public virtual string TenantId { get; set; }
    }

    public class EventLoggingSettings
    {
        public AzureServiceBusSettings AzureServiceBus { get; set; } = new AzureServiceBusSettings();
        public RabbitMqSettings RabbitMq { get; set; } = new RabbitMqSettings();
        public int IntegrationCacheRefreshIntervalMinutes { get; set; } = 10;
        public int MaxRetries { get; set; } = 3;

        public class AzureServiceBusSettings
        {
            public static readonly TimeSpan DefaultDeadLetterSweepInterval = TimeSpan.FromHours(1);

            private string _connectionString;
            private string _eventTopicName;
            private string _integrationTopicName;

            public virtual int DefaultMaxConcurrentCalls { get; set; } = 1;
            public virtual int DefaultPrefetchCount { get; set; } = 0;

            public virtual TimeSpan IntegrationMessageTimeToLive { get; set; } = TimeSpan.Zero;
            public virtual TimeSpan DeadLetterRetention { get; set; } = TimeSpan.Zero;
            public virtual TimeSpan DeadLetterSweepInterval { get; set; } = DefaultDeadLetterSweepInterval;

            public virtual string EventRepositorySubscriptionName { get; set; } = "events-write-subscription";
            public virtual string SlackEventSubscriptionName { get; set; } = "events-slack-subscription";
            public virtual string SlackIntegrationSubscriptionName { get; set; } = "integration-slack-subscription";
            public virtual string WebhookEventSubscriptionName { get; set; } = "events-webhook-subscription";
            public virtual string WebhookIntegrationSubscriptionName { get; set; } = "integration-webhook-subscription";
            public virtual string HecEventSubscriptionName { get; set; } = "events-hec-subscription";
            public virtual string HecIntegrationSubscriptionName { get; set; } = "integration-hec-subscription";
            public virtual string DatadogEventSubscriptionName { get; set; } = "events-datadog-subscription";
            public virtual string DatadogIntegrationSubscriptionName { get; set; } = "integration-datadog-subscription";
            public virtual string TeamsEventSubscriptionName { get; set; } = "events-teams-subscription";
            public virtual string TeamsIntegrationSubscriptionName { get; set; } = "integration-teams-subscription";

            public string ConnectionString
            {
                get => _connectionString;
                set => _connectionString = value?.Trim('"');
            }

            public string EventTopicName
            {
                get => _eventTopicName;
                set => _eventTopicName = value?.Trim('"');
            }

            public string IntegrationTopicName
            {
                get => _integrationTopicName;
                set => _integrationTopicName = value?.Trim('"');
            }
        }

        public class RabbitMqSettings
        {
            private string _hostName;
            private string _username;
            private string _password;
            private string _eventExchangeName;
            private string _integrationExchangeName;

            public int RetryTiming { get; set; } = 30000; // 30s
            public bool UseDelayPlugin { get; set; } = false;

            public TimeSpan DeadLetterTimeToLive { get; set; } = TimeSpan.Zero;

            public virtual string EventRepositoryQueueName { get; set; } = "events-write-queue";
            public virtual string IntegrationDeadLetterQueueName { get; set; } = "integration-dead-letter-queue";
            public virtual string SlackEventsQueueName { get; set; } = "events-slack-queue";
            public virtual string SlackIntegrationQueueName { get; set; } = "integration-slack-queue";
            public virtual string SlackIntegrationRetryQueueName { get; set; } = "integration-slack-retry-queue";
            public virtual string WebhookEventsQueueName { get; set; } = "events-webhook-queue";
            public virtual string WebhookIntegrationQueueName { get; set; } = "integration-webhook-queue";
            public virtual string WebhookIntegrationRetryQueueName { get; set; } = "integration-webhook-retry-queue";
            public virtual string HecEventsQueueName { get; set; } = "events-hec-queue";
            public virtual string HecIntegrationQueueName { get; set; } = "integration-hec-queue";
            public virtual string HecIntegrationRetryQueueName { get; set; } = "integration-hec-retry-queue";
            public virtual string DatadogEventsQueueName { get; set; } = "events-datadog-queue";
            public virtual string DatadogIntegrationQueueName { get; set; } = "integration-datadog-queue";
            public virtual string DatadogIntegrationRetryQueueName { get; set; } = "integration-datadog-retry-queue";
            public virtual string TeamsEventsQueueName { get; set; } = "events-teams-queue";
            public virtual string TeamsIntegrationQueueName { get; set; } = "integration-teams-queue";
            public virtual string TeamsIntegrationRetryQueueName { get; set; } = "integration-teams-retry-queue";

            public string HostName
            {
                get => _hostName;
                set => _hostName = value?.Trim('"');
            }
            public string Username
            {
                get => _username;
                set => _username = value?.Trim('"');
            }
            public string Password
            {
                get => _password;
                set => _password = value?.Trim('"');
            }
            public string EventExchangeName
            {
                get => _eventExchangeName;
                set => _eventExchangeName = value?.Trim('"');
            }
            public string IntegrationExchangeName
            {
                get => _integrationExchangeName;
                set => _integrationExchangeName = value?.Trim('"');
            }
        }
    }

    public class AzureQueueEventSettings : IConnectionStringSettings
    {
        private string _connectionString;
        private string _queueName;

        public string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value?.Trim('"');
        }

        public string QueueName
        {
            get => _queueName;
            set => _queueName = value?.Trim('"');
        }
    }

    public class ConnectionStringSettings : IConnectionStringSettings
    {
        private string _connectionString;

        public string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value?.Trim('"');
        }
    }

    public class FileStorageSettings : IFileStorageSettings
    {
        private readonly GlobalSettings _globalSettings;
        private readonly string _urlName;
        private readonly string _directoryName;
        private string _connectionString;
        private string _baseDirectory;
        private string _baseUrl;

        public FileStorageSettings(GlobalSettings globalSettings, string urlName, string directoryName)
        {
            _globalSettings = globalSettings;
            _urlName = urlName;
            _directoryName = directoryName;
        }

        public string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value?.Trim('"');
        }

        public string BaseDirectory
        {
            get => _globalSettings.BuildDirectory(_baseDirectory, string.Concat("/core/", _directoryName));
            set => _baseDirectory = value;
        }

        public string BaseUrl
        {
            get => _globalSettings.BuildExternalUri(_baseUrl, _urlName);
            set => _baseUrl = value;
        }
    }

    public class MailSettings
    {
        private ConnectionStringSettings _connectionStringSettings;
        public string ConnectionString
        {
            get => _connectionStringSettings?.ConnectionString;
            set
            {
                if (_connectionStringSettings == null)
                {
                    _connectionStringSettings = new ConnectionStringSettings();
                }
                _connectionStringSettings.ConnectionString = value;
            }
        }
        public string ReplyToEmail { get; set; }
        public string SupportReplyToEmail { get; set; }
        public string AmazonConfigSetName { get; set; }
        public SmtpSettings Smtp { get; set; } = new SmtpSettings();
        public string SendGridApiKey { get; set; }
        public int? SendGridPercentage { get; set; }
        public string SendGridApiHost { get; set; } = "https://api.sendgrid.com";

        public class SmtpSettings
        {
            public string Host { get; set; }
            public int Port { get; set; } = 25;
            public bool StartTls { get; set; } = false;
            public bool Ssl { get; set; } = false;
            public bool SslOverride { get; set; } = false;
            public string Username { get; set; }
            public string Password { get; set; }
            public bool TrustServer { get; set; } = false;
        }
    }

    public class IdentityServerSettings : ICertificateSettings
    {
        public string CertificateLocation { get; set; } = "identity.pfx";
        public string CertificateThumbprint { get; set; }
        public string CertificatePassword { get; set; }
        /// <summary>
        /// The name of the active Identity signing certificate blob. A cloud host loads this blob from the
        /// "certificates" container when no thumbprint is set. The password and the storage connection string
        /// must have values. A self-hosted host does not use this setting.
        /// </summary>
        public string BlobName { get; set; } = "identity.pfx";
        /// <summary>
        /// The staged Identity signing certificate. When <see cref="FutureCertificateSettings.Enabled"/> is true,
        /// the host publishes the certificate key for token validation. When <see cref="FutureCertificateSettings.Active"/>
        /// is also true, the host signs tokens with this certificate. A cloud host and a self-hosted host use this setting.
        /// </summary>
        public FutureCertificateSettings FutureCertificate { get; set; } = new();
        /// <summary>
        /// The retired Identity signing certificates. The host publishes the key of each enabled certificate
        /// for token validation, but does not sign tokens with it. A cloud host and a self-hosted host use this setting.
        /// </summary>
        public RetiredCertificateSettings[] ValidationCertificates { get; set; } = [];
        public string RedisConnectionString { get; set; }
        public string CosmosConnectionString { get; set; }
        public string LicenseKey { get; set; } = "eyJhbGciOiJQUzI1NiIsImtpZCI6IklkZW50aXR5U2VydmVyTGljZW5zZUtleS83Y2VhZGJiNzgxMzA0NjllODgwNjg5MTAyNTQxNGYxNiIsInR5cCI6ImxpY2Vuc2Urand0In0.eyJpc3MiOiJodHRwczovL2R1ZW5kZXNvZnR3YXJlLmNvbSIsImF1ZCI6IklkZW50aXR5U2VydmVyIiwiaWF0IjoxNzY1MDY1NjAwLCJleHAiOjE3OTY1MTUyMDAsImNvbXBhbnlfbmFtZSI6IkJpdHdhcmRlbiBJbmMuIiwiY29udGFjdF9pbmZvIjoiY29udGFjdEBkdWVuZGVzb2Z0d2FyZS5jb20iLCJlZGl0aW9uIjoiU3RhcnRlciIsImlkIjoiOTUxNSIsImZlYXR1cmUiOlsiaXN2IiwidW5saW1pdGVkX2NsaWVudHMiXSwiY2xpZW50X2xpbWl0IjowfQ.rWUsq-XBKNwPG7BRKG-vShXHuyHLHJCh0sEWdWT4Rkz4ArIPOAepEp9wNya-hxFKkBTFlPaQ5IKk4wDTvkQkuq1qaI_v6kSCdaP9fvXp0rmh4KcFEffVLB-wAOK2S2Cld5DzdyCoskUUfwNQP7xuLsz2Ydxe_whSRIdv8bsMbvTC3Kl8PYZPZ4MxqW8rSZ_mEuCpSe5-Q40sB7aiu_7YmWLJaKrfBTIqYH-XuzQj36Aemoei0efcntej-gvxovy-5SiSEsGuRZj41rjEZYOuj5KgHihJViO1VDHK6CNtlu2Ks8bkv6G2hO-TkF16Y28ywEG_beLEf_s5dzhbDBDbvA";
        /// <summary>
        /// Sliding lifetime of a refresh token in seconds.
        ///
        /// Each time the refresh token is used before the sliding window ends, its lifetime is extended by another SlidingRefreshTokenLifetimeSeconds.
        ///
        /// If AbsoluteRefreshTokenLifetimeSeconds > 0, the sliding extensions are bounded by the absolute maximum lifetime.
        /// If SlidingRefreshTokenLifetimeSeconds = 0, sliding mode is invalid (refresh tokens cannot be used).
        /// </summary>
        public int? SlidingRefreshTokenLifetimeSeconds { get; set; }
        /// <summary>
        /// Maximum lifetime of a refresh token in seconds.
        ///
        /// Token cannot be refreshed by any means beyond the absolute refresh expiration.
        ///
        /// When setting this value to 0, the following effect applies:
        ///     If ApplyAbsoluteExpirationOnRefreshToken is set to true, the behavior is the same as when no refresh tokens are used.
        ///     If ApplyAbsoluteExpirationOnRefreshToken is set to false, refresh tokens only expire after the SlidingRefreshTokenLifetimeSeconds has passed.
        /// </summary>
        public int? AbsoluteRefreshTokenLifetimeSeconds { get; set; }
        /// <summary>
        /// Controls whether refresh tokens expire absolutely or on a sliding window basis.
        ///
        /// Absolute:
        ///     Token expires at a fixed point in time (defined by AbsoluteRefreshTokenLifetimeSeconds). Usage does not extend lifetime.
        ///
        /// Sliding(default):
        ///     Token lifetime is renewed on each use, by the amount in SlidingRefreshTokenLifetimeSeconds. Extensions stop once AbsoluteRefreshTokenLifetimeSeconds is reached (if set > 0).
        /// </summary>
        public bool ApplyAbsoluteExpirationOnRefreshToken { get; set; } = false;
        /// <summary>
        /// Access token lifetime override in seconds, applied to the interactive static
        /// clients (web, mobile, browser, desktop, cli). The directory connector is
        /// deliberately excluded because its headless-service model relies on a longer
        /// lifetime. API-key providers and the Send client are unaffected. When null,
        /// each client keeps its built-in default. Must be greater than 0 if set.
        /// </summary>
        public int? AccessTokenLifetimeSeconds { get; set; }
    }

#nullable enable
    /// <summary>
    /// A staged certificate that replaces the active certificate of its role. A cloud host loads it from blob storage
    /// or from the certificate store. A self-hosted host loads it from a file.
    /// </summary>
    public class FutureCertificateSettings : ICertificateSettings
    {
        /// <inheritdoc/>
        public string? CertificateLocation { get; set; }
        /// <inheritdoc/>
        public string? CertificateThumbprint { get; set; }
        /// <inheritdoc/>
        public string? CertificatePassword { get; set; }
        /// <inheritdoc/>
        public string? BlobName { get; set; }
        /// <summary>
        /// When true, the host loads this certificate, and startup stops if the certificate does not load.
        /// When false, the host ignores this slot. The default is false.
        /// A cloud host and a self-hosted host use this setting.
        /// </summary>
        public bool Enabled { get; set; }
        /// <summary>
        /// When true, and <see cref="Enabled"/> is true, this certificate becomes the active certificate of its role.
        /// The host then ignores the root certificate settings of the role. The default is false.
        /// A cloud host and a self-hosted host use this setting.
        /// </summary>
        public bool Active { get; set; }
    }

    /// <summary>
    /// A retired certificate that the host keeps for validation or decryption only. A cloud host loads it from blob storage
    /// or from the certificate store. A self-hosted host loads it from a file.
    /// </summary>
    public class RetiredCertificateSettings : ICertificateSettings
    {
        /// <inheritdoc/>
        public string? CertificateLocation { get; set; }
        /// <inheritdoc/>
        public string? CertificateThumbprint { get; set; }
        /// <inheritdoc/>
        public string? CertificatePassword { get; set; }
        /// <inheritdoc/>
        public string? BlobName { get; set; }
        /// <summary>
        /// When true, the host loads this certificate, and startup stops if the certificate does not load.
        /// When false, the host ignores this entry. The default is true.
        /// A cloud host and a self-hosted host use this setting.
        /// </summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>
    /// The SSO signing certificates. The root fields identify the active SSO signing certificate,
    /// unless an enabled <see cref="FutureCertificate"/> is active. The active certificate signs the SSO host OIDC tokens,
    /// the SAML requests, and the SAML metadata.
    /// In cloud, the SSO host must set this role, or startup fails, unless it is a Development host.
    /// A self-hosted or Development SSO host may leave this role not set. The role then uses the Identity active,
    /// staged, and retired certificates, in addition to its own staged and retired certificates.
    /// The root fields have no default value.
    /// </summary>
    public class SsoServerSettings : ICertificateSettings
    {
        /// <inheritdoc/>
        public string? CertificateLocation { get; set; }
        /// <inheritdoc/>
        public string? CertificateThumbprint { get; set; }
        /// <inheritdoc/>
        public string? CertificatePassword { get; set; }
        /// <inheritdoc/>
        public string? BlobName { get; set; }
        /// <summary>
        /// The staged SSO signing certificate. When <see cref="FutureCertificateSettings.Enabled"/> is true,
        /// the host publishes the certificate key for OIDC token validation. The SAML metadata then lists the certificate
        /// as a future signing certificate. When <see cref="FutureCertificateSettings.Active"/> is also true,
        /// the host signs with this certificate. A cloud host and a self-hosted host may use this setting.
        /// </summary>
        public FutureCertificateSettings FutureCertificate { get; set; } = new();
        /// <summary>
        /// The retired SSO signing certificates. The host publishes the key of each enabled certificate
        /// for OIDC token validation, but does not sign with it. A cloud host and a self-hosted host may use this setting.
        /// </summary>
        public RetiredCertificateSettings[] ValidationCertificates { get; set; } = [];
        /// <summary>
        /// The SSO encryption certificates. The host decrypts SAML assertions with them.
        /// A cloud host and a self-hosted host may use this setting.
        /// </summary>
        public SsoServerEncryptionSettings Encryption { get; set; } = new();
    }

    /// <summary>
    /// The SSO encryption certificates. The root fields identify the active SSO encryption certificate,
    /// unless an enabled <see cref="FutureCertificate"/> is active. The host decrypts SAML assertions with
    /// the active certificate. The SAML metadata publishes it.
    /// In cloud, the SSO host must set this role, or startup fails, unless it is a Development host.
    /// A self-hosted or Development SSO host may leave this role not set. The role then uses the Identity active
    /// and staged certificates, in addition to its own staged and retired certificates.
    /// The root fields have no default value.
    /// </summary>
    public class SsoServerEncryptionSettings : ICertificateSettings
    {
        /// <inheritdoc/>
        public string? CertificateLocation { get; set; }
        /// <inheritdoc/>
        public string? CertificateThumbprint { get; set; }
        /// <inheritdoc/>
        public string? CertificatePassword { get; set; }
        /// <inheritdoc/>
        public string? BlobName { get; set; }
        /// <summary>
        /// The staged SSO encryption certificate. When <see cref="FutureCertificateSettings.Enabled"/> is true,
        /// the host decrypts SAML assertions with this certificate. The SAML metadata does not publish it.
        /// When <see cref="FutureCertificateSettings.Active"/> is also true, this certificate becomes the active
        /// encryption certificate. A cloud host and a self-hosted host may use this setting.
        /// </summary>
        public FutureCertificateSettings FutureCertificate { get; set; } = new();
        /// <summary>
        /// The retired SSO encryption certificates. The host decrypts SAML assertions with each enabled certificate.
        /// The SAML metadata does not publish them. A cloud host and a self-hosted host may use this setting.
        /// </summary>
        public RetiredCertificateSettings[] DecryptionCertificates { get; set; } = [];
    }

    public class DataProtectionSettings
    {
        private readonly GlobalSettings _globalSettings;

        private string? _directory;

        public DataProtectionSettings(GlobalSettings globalSettings)
        {
            _globalSettings = globalSettings;
        }

        public string? CertificateThumbprint { get; set; }

        public string BlobName { get; set; } = "dataprotection.pfx";

        public string? CertificatePassword { get; set; }

        public KeyProtectionPolicyType KeyProtectionPolicy { get; set; } =
            KeyProtectionPolicyType.Certificate;

        public string Directory
        {
            get => _globalSettings.BuildDirectory(_directory, "/core/aspnet-dataprotection");
            set => _directory = value;
        }

        public CertificateInfo[] UnprotectCertificates { get; set; } = [];

        /// <summary>
        /// Stages a new protection certificate so its secret (Password) can be deployed before
        /// the non-secret (FileName) without causing a startup failure. When Enabled is false the
        /// entry is completely ignored. When Enabled is true the pending cert becomes the active
        /// protection certificate and BlobName/CertificatePassword are ignored entirely, which
        /// means they can be updated to match the new cert at any time without coordination.
        /// The old protection certificate must be added to UnprotectCertificates explicitly
        /// before activating PendingProtection to keep existing keys readable.
        /// </summary>
        public PendingProtectionSettings? PendingProtection { get; set; }

        /// <summary>
        /// Defines how ASP.NET Core data-protection keys are protected at rest.
        /// Migration between types is not supported.
        /// </summary>
        public enum KeyProtectionPolicyType
        {
            /// <summary>
            /// ASP.NET Core data-protection keys are wrapped using the configured certificate.
            /// </summary>
            Certificate = 0,

            /// <summary>
            /// Keys are persisted without application-level certificate wrapping and rely on storage
            /// encryption at rest and access controls.
            /// </summary>
            StorageManaged = 1,
        }

        public class CertificateInfo
        {
            public required string FileName { get; set; }
            public required string Password { get; set; }
            public bool Enabled { get; set; } = true;
        }

        public class PendingProtectionSettings
        {
            public string? FileName { get; set; }
            public string? Password { get; set; }
            public bool Enabled { get; set; }
        }
    }
#nullable disable

    public class NotificationsSettings : ConnectionStringSettings
    {
        public string RedisConnectionString { get; set; }
    }

    public class NotificationHubSettings
    {
        private string _connectionString;

        public string ConnectionString
        {
            get => _connectionString;
            set => _connectionString = value?.Trim('"');
        }
        public string HubName { get; set; }
        /// <summary>
        /// Enables TestSend on the Azure Notification Hub, which allows tracing of the request through the hub and to the platform-specific push notification service (PNS).
        /// Enabling this will result in delayed responses because the Hub must wait on delivery to the PNS.  This should ONLY be enabled in a non-production environment, as results are throttled.
        /// </summary>
        public bool EnableSendTracing { get; set; } = false;
        /// <summary>
        /// The date and time at which registration will be enabled.
        ///
        /// **This value should not be updated once set, as it is used to determine installation location of devices.**
        ///
        /// If null, registration is disabled.
        ///
        /// </summary>
        public DateTime? RegistrationStartDate { get; set; }
        /// <summary>
        /// The date and time at which registration will be disabled.
        ///
        /// **This value should not be updated once set, as it is used to determine installation location of devices.**
        ///
        /// If null, hub registration has no yet known expiry.
        /// </summary>
        public DateTime? RegistrationEndDate { get; set; }
    }

    public class NotificationHubPoolSettings
    {
        /// <summary>
        /// List of Notification Hub settings to use for sending push notifications.
        ///
        /// Note that hubs on the same namespace share active device limits, so multiple namespaces should be used to increase capacity.
        /// </summary>
        public List<NotificationHubSettings> NotificationHubs { get; set; } = new();
    }

    public class YubicoSettings
    {
        public string ClientId { get; set; }
        public string Key { get; set; }
        public string[] ValidationUrls { get; set; }
    }

    public class DuoSettings
    {
        public string AKey { get; set; }
    }

    public class WebAuthnSettings
    {
        public int PremiumMaximumAllowedCredentials { get; set; } = 10;
        public int NonPremiumMaximumAllowedCredentials { get; set; } = 5;

        private const string _algorithmsNeedingReviewKey =
            $"{nameof(GlobalSettings)}:{nameof(GlobalSettings.WebAuthn)}:{nameof(AlgorithmsNeedingReview)}";
        private string[] _algorithmsNeedingReview = [];

        /// <summary>
        /// Case-insensitive <see cref="COSE.Algorithm"/> names of the key algorithms whose WebAuthn credentials need
        /// user review. Read <see cref="CoseAlgorithmsNeedingReview"/> for the parsed values.
        /// </summary>
        /// <remarks>
        /// A string array so that a wrong entry stops startup of every service that binds <see cref="GlobalSettings"/>.
        /// Binding an enum array skips entries that it cannot convert, with no error.
        /// </remarks>
        /// <exception cref="ArgumentException">A value is not a COSE algorithm name, for example a number.</exception>
        public string[] AlgorithmsNeedingReview
        {
            get => _algorithmsNeedingReview;
            set
            {
                var names = value ?? [];
                CoseAlgorithmsNeedingReview = names.Select(ParseCoseAlgorithmName).ToList();
                _algorithmsNeedingReview = names;
            }
        }

        /// <summary>
        /// The algorithms named in <see cref="AlgorithmsNeedingReview"/>.
        /// </summary>
        public IReadOnlyList<COSE.Algorithm> CoseAlgorithmsNeedingReview { get; private set; } = [];

        private static COSE.Algorithm ParseCoseAlgorithmName(string name)
        {
            // Enum.TryParse also accepts numbers, so match against the names.
            var trimmedName = name?.Trim();
            var match = Enum.GetNames<COSE.Algorithm>()
                .FirstOrDefault(n => string.Equals(n, trimmedName, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                throw new ArgumentException(
                    $"'{name}' in {_algorithmsNeedingReviewKey} is not a COSE algorithm name. " +
                    "Use a name such as RS256.");
            }

            return Enum.Parse<COSE.Algorithm>(match);
        }
    }

    public class BraintreeSettings
    {
        public bool Production { get; set; }
        public string MerchantId { get; set; }
        public string PublicKey { get; set; }
        public string PrivateKey { get; set; }
    }

    public class ImportCiphersLimitationSettings
    {
        public int CiphersLimit { get; set; }
        public int CollectionRelationshipsLimit { get; set; }
        public int CollectionsLimit { get; set; }
        public int FoldersLimit { get; set; }
        public int FolderRelationshipsLimit { get; set; }
    }

    public class BitPaySettings
    {
        public bool Production { get; set; }
        public string Token { get; set; }
        public string NotificationUrl { get; set; }
        public string WebhookKey { get; set; }
    }

    public class InstallationSettings : IInstallationSettings
    {
        private string _identityUri;
        private string _apiUri;

        public Guid Id { get; set; }
        public string Key { get; set; }
        public string IdentityUri
        {
            get => string.IsNullOrWhiteSpace(_identityUri) ? "https://identity.bitwarden.com" : _identityUri;
            set => _identityUri = value;
        }
        public string ApiUri
        {
            get => string.IsNullOrWhiteSpace(_apiUri) ? "https://api.bitwarden.com" : _apiUri;
            set => _apiUri = value;
        }

    }

    public class AmazonSettings
    {
        public string AccessKeyId { get; set; }
        public string AccessKeySecret { get; set; }
        public string Region { get; set; }
    }

    public class AppleIapSettings
    {
        public string Password { get; set; }
        public bool AppInReview { get; set; }
    }

    public class SsoSettings : ISsoSettings
    {
        private string _rsa15DeprecationDate;

        public int CacheLifetimeInSeconds { get; set; } = 60;
        public double SsoTokenLifetimeInSeconds { get; set; } = 5;
        public bool EnforceSsoPolicyForAllUsers { get; set; }
        /// <summary>
        /// Minimum number of days between RSA 1.5 deprecation emails to one organization.
        /// The default is 7. A value of 0 or less turns the email off.
        /// </summary>
        public int Rsa15DeprecationEmailCooldownInDays { get; set; } = 7;
        /// <summary>
        /// Date shown in the RSA 1.5 deprecation email, as display text.
        /// The default is "January 19, 2027". An empty or whitespace value uses the default.
        /// </summary>
        public string Rsa15DeprecationDate
        {
            get => string.IsNullOrWhiteSpace(_rsa15DeprecationDate) ? "January 19, 2027" : _rsa15DeprecationDate;
            set => _rsa15DeprecationDate = value;
        }
    }

    public class StripeSettings
    {
        public string ApiKey { get; set; }
        public int MaxNetworkRetries { get; set; } = 2;
        public string PremiumCheckoutSuccessUrl { get; set; }
        public string PremiumCheckoutCancelUrl { get; set; }
        public string BrowserPremiumCheckoutSuccessUrl { get; set; }
        public string BrowserPremiumCheckoutCancelUrl { get; set; }
        public string DesktopPremiumCheckoutSuccessUrl { get; set; }
        public string DesktopPremiumCheckoutCancelUrl { get; set; }
    }

    public class DistributedIpRateLimitingSettings
    {
        public string RedisConnectionString { get; set; }
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Maximum number of Redis timeouts that can be experienced within the sliding timeout
        /// window before IP rate limiting is temporarily disabled.
        /// TODO: Determine/discuss a suitable maximum
        /// </summary>
        public int MaxRedisTimeoutsThreshold { get; set; } = 10;

        /// <summary>
        /// Length of the sliding window in seconds to track Redis timeout exceptions.
        /// TODO: Determine/discuss a suitable sliding window
        /// </summary>
        public int SlidingWindowSeconds { get; set; } = 120;
    }

    public class PasswordlessAuthSettings : IPasswordlessAuthSettings
    {
        public bool KnownDevicesOnly { get; set; } = true;
        public TimeSpan UserRequestExpiration { get; set; } = TimeSpan.FromMinutes(15);
        public TimeSpan AdminRequestExpiration { get; set; } = TimeSpan.FromDays(7);
        public TimeSpan AfterAdminApprovalExpiration { get; set; } = TimeSpan.FromHours(12);
    }

    public class DomainVerificationSettings : IDomainVerificationSettings
    {
        public int VerificationInterval { get; set; } = 12;
        public int ExpirationPeriod { get; set; } = 7;
    }

    public class LaunchDarklySettings : ILaunchDarklySettings
    {
        public string SdkKey { get; set; }
        public string FlagDataFilePath { get; set; } = "flags.json";
        public Dictionary<string, string> FlagValues { get; set; } = new Dictionary<string, string>();
    }

    public class DistributedCacheSettings
    {
        public virtual IConnectionStringSettings Redis { get; set; } = new ConnectionStringSettings();
        public virtual IConnectionStringSettings Cosmos { get; set; } = new ConnectionStringSettings();
        public ExtendedCacheSettings DefaultExtendedCache { get; set; } = new ExtendedCacheSettings();
    }

    /// <summary>
    /// A collection of Settings for customizing the FusionCache used in extended caching. Defaults are
    /// provided for every attribute so that only specific values need to be overridden if needed.
    /// </summary>
    public class ExtendedCacheSettings
    {
        public bool EnableDistributedCache { get; set; } = true;
        public bool UseSharedDistributedCache { get; set; } = true;
        public IConnectionStringSettings Redis { get; set; } = new ConnectionStringSettings();
        public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(30);
        public bool IsFailSafeEnabled { get; set; } = true;
        public TimeSpan FailSafeMaxDuration { get; set; } = TimeSpan.FromHours(2);
        public TimeSpan FailSafeThrottleDuration { get; set; } = TimeSpan.FromSeconds(30);
        public float? EagerRefreshThreshold { get; set; } = 0.9f;
        public TimeSpan FactorySoftTimeout { get; set; } = TimeSpan.FromMilliseconds(100);
        public TimeSpan FactoryHardTimeout { get; set; } = TimeSpan.FromMilliseconds(1500);
        public TimeSpan DistributedCacheSoftTimeout { get; set; } = TimeSpan.FromSeconds(1);
        public TimeSpan DistributedCacheHardTimeout { get; set; } = TimeSpan.FromSeconds(2);
        public bool AllowBackgroundDistributedCacheOperations { get; set; } = true;
        public TimeSpan JitterMaxDuration { get; set; } = TimeSpan.FromSeconds(2);
        public TimeSpan DistributedCacheCircuitBreakerDuration { get; set; } = TimeSpan.FromSeconds(30);
    }

    public class WebPushSettings : IWebPushSettings
    {
        public string VapidPublicKey { get; set; }
    }

    public class Fido2Settings
    {
        public HashSet<string> Origins { get; set; }

        /// <summary>
        /// The COSE algorithm names (for example "ES256" and "RS256") that a WebAuthn credential can use.
        /// When this list is not present or is empty, the server allows all algorithms in
        /// <see cref="Bit.Core.Auth.Utilities.WebAuthnCredentialAlgorithms.PreferenceOrder"/>.
        /// An unknown name stops the server at startup.
        /// </summary>
        /// <remarks>
        /// Set each algorithm with an indexed key, for example <c>globalSettings__fido2__allowedAlgorithms__0=ES256</c>
        /// and <c>globalSettings__fido2__allowedAlgorithms__1=RS256</c>. One non-blank value, for example
        /// <c>globalSettings__fido2__allowedAlgorithms=ES256,RS256</c>, stops the server at startup.
        /// Use this setting to limit the algorithms that a deployment, for example a self-hosted server, accepts.
        /// A deployment that requires FIPS-validated cryptography, for example a FedRAMP deployment, removes "EdDSA",
        /// because fido2-net-lib verifies EdDSA through libsodium, which is not a FIPS-validated cryptographic module.
        /// </remarks>
        public List<string> AllowedAlgorithms { get; set; }
    }

    public class CommunicationSettings : ICommunicationSettings
    {
        public string Bootstrap { get; set; } = "none";
        public ISsoCookieVendorSettings SsoCookieVendor { get; set; } = new SsoCookieVendorSettings();
    }

    public class SsoCookieVendorSettings : ISsoCookieVendorSettings
    {
        public string IdpLoginUrl { get; set; }
        public string CookieName { get; set; }
        public string CookieDomain { get; set; }
    }
}
