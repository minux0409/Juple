using System.Net;
using System.Net.Sockets;
using Azure.Storage.Blobs;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Juple.Application.Collections;
using Juple.Application.Collections.GetCollectionShare;
using Juple.Application.Collections.Public;
using Juple.Application.Collections.Access;
using Juple.Application.Users.Profile;
using Juple.Application.Collections.Collaboration;
using Juple.Application.Collections.Locking;
using Juple.Application.Collections.SharePassword;
using Juple.Application.Notifications;
using Juple.Infrastructure.Notifications;
using Juple.Infrastructure.Users;
using Juple.Application.Images;
using Juple.Application.Images.BlobCleanup;
using Juple.Application.Inbox;
using Juple.Application.Items;
using Juple.Application.Items.InstagramMetadataCandidate;
using Juple.Application.Items.InstagramMetadataRetry;
using Juple.Application.Push;
using Juple.Application.UrlMetadata;
using Juple.Application.Users.CurrentUser;
using Juple.Application.Users.BootstrapCurrentUser;
using Juple.Application.Users.DeleteAccount;
using Juple.Infrastructure.Collections;
using Juple.Infrastructure.Images;
using Juple.Infrastructure.Images.BlobCleanup;
using Juple.Infrastructure.Items;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Push;
using Juple.Infrastructure.Storage;
using Juple.Infrastructure.UrlMetadata;
using Juple.Infrastructure.Users.BootstrapCurrentUser;
using Juple.Infrastructure.Users.CurrentUser;
using Juple.Infrastructure.Users.DeleteAccount;

namespace Juple.Infrastructure;

public static class DependencyInjection
{
    private static readonly Juple.Infrastructure.Persistence.Diagnostics.RequestSqlTimingInterceptor RequestSqlTimingInterceptorInstance = new();
    private static readonly Juple.Infrastructure.Persistence.Diagnostics.RequestConnectionTimingInterceptor RequestConnectionTimingInterceptorInstance = new();

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("JupleDatabase");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:JupleDatabase is required to configure JupleDbContext.");
        }

        services.AddDbContext<JupleDbContext>(options =>
            options
                .UseSqlServer(connectionString)
                // Inert unless the API's request timing is on (see Juple.Api/Diagnostics/RequestTimingMiddleware).
                .AddInterceptors(RequestSqlTimingInterceptorInstance, RequestConnectionTimingInterceptorInstance));
        services.AddScoped<ICurrentUserProvisioningStore, CurrentUserProvisioningStore>();
        services.AddScoped<ICurrentJupleUserAccessor, CurrentJupleUserAccessor>();
        services.AddScoped<Juple.Application.Identity.ISocialAccountStore, Juple.Infrastructure.Identity.SocialAccountStore>();
        services.AddScoped<Juple.Application.Identity.IAuthFlowStore, Juple.Infrastructure.Identity.AuthFlowStore>();
        services.AddScoped<Juple.Application.Identity.IAuthSessionService, Juple.Infrastructure.Identity.AuthSessionService>();
        // Sign-in lifecycle. Revocation is registered in every mode: account deletion (API) and the retry pass (Job) both use it,
        // and it does nothing until the Apple key and the sealing keys are configured.
        services.AddHttpClient(Juple.Infrastructure.Identity.AppleTokenRevoker.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton<Juple.Application.Identity.IProviderTokenProtector, Juple.Infrastructure.Identity.ProviderTokenProtector>();
        services.AddSingleton<Juple.Application.Identity.IAppleTokenRevoker, Juple.Infrastructure.Identity.AppleTokenRevoker>();
        services.AddScoped<Juple.Application.Identity.IAppleRevocationStore, Juple.Infrastructure.Identity.AppleRevocationStore>();
        services.AddScoped<Juple.Application.Identity.IAppleRevocationService, Juple.Infrastructure.Identity.AppleRevocationService>();
        services.AddScoped<Juple.Application.Identity.SensitiveActionProofs>();
        services.AddScoped<Juple.Application.Admin.IMemberDeletionStore, Juple.Infrastructure.Admin.MemberDeletionStore>();
        services.AddScoped<Juple.Application.Admin.AdminMemberDeletionService>();
        services.AddScoped<Juple.Application.Admin.IAppleReviewStore, Juple.Infrastructure.Admin.AppleReviewStore>();
        services.AddScoped<Juple.Application.Billing.IEntitlementStore, Juple.Infrastructure.Billing.EntitlementStore>();
        services.AddScoped<Juple.Infrastructure.Billing.MembershipGrantStore>();
        services.AddScoped<Juple.Application.Billing.IMembershipGrantReader>(sp => sp.GetRequiredService<Juple.Infrastructure.Billing.MembershipGrantStore>());
        services.AddScoped<Juple.Application.Admin.IAdminMembershipStore>(sp => sp.GetRequiredService<Juple.Infrastructure.Billing.MembershipGrantStore>());
        services.AddScoped<Juple.Application.Billing.ICollectionOwnerLookup, Juple.Infrastructure.Billing.CollectionOwnerLookup>();
        services.AddScoped<Juple.Application.Retention.IRetentionStore, Juple.Infrastructure.Retention.RetentionStore>();
        services.AddSingleton<Juple.Application.Admin.IAdminAccessLog, Juple.Infrastructure.Admin.AdminAccessLog>();
        services.AddScoped<Juple.Application.Admin.IAdminRecordRetentionStore, Juple.Infrastructure.Admin.AdminRecordRetentionStore>();
        services.AddScoped<Juple.Application.Admin.IAdminRetentionReadStore, Juple.Infrastructure.Admin.AdminRetentionReadStore>();
        services.AddSingleton(configuration.GetSection(Juple.Application.Retention.RetentionOptions.SectionName).Get<Juple.Application.Retention.RetentionOptions>()
            ?? new Juple.Application.Retention.RetentionOptions());
        services.AddScoped<Juple.Application.Retention.IRetentionCleanupService, Juple.Application.Retention.RetentionCleanupService>();
        // Google Play billing (R39-B1). Everything here is inert until Billing:Google:Enabled: nothing reads a credential at startup.
        services.AddScoped<Juple.Application.Billing.GooglePlay.IGoogleBillingStore, Juple.Infrastructure.Billing.GoogleBillingStore>();
        services.AddSingleton<Juple.Infrastructure.Billing.IGoogleCredentialSource, Juple.Infrastructure.Billing.ConfiguredServiceAccountCredentialSource>();
        services.AddSingleton<Juple.Application.Billing.GooglePlay.IGooglePlayClient, Juple.Infrastructure.Billing.GooglePlayClient>();
        services.AddSingleton<Juple.Application.Billing.GooglePlay.IBillingTelemetry, Juple.Infrastructure.Billing.BillingTelemetry>();
        services.AddSingleton<Juple.Application.Billing.GooglePlay.IPubSubPushAuthenticator, Juple.Infrastructure.Billing.GooglePubSubOidcAuthenticator>();
        if (string.IsNullOrWhiteSpace(configuration["Billing:Events:ServiceBusNamespace"]))
        {
            services.AddSingleton<Juple.Application.Billing.GooglePlay.IBillingEventSignal, Juple.Infrastructure.Billing.NullBillingEventSignal>();
        }
        else
        {
            services.AddSingleton<Juple.Application.Billing.GooglePlay.IBillingEventSignal, Juple.Infrastructure.Billing.ServiceBusBillingEventSignal>();
        }

        // Apple App Store billing: the same inert-until-enabled pattern (no credential is read at startup).
        services.AddScoped<Juple.Application.Billing.Apple.IAppleBillingStore, Juple.Infrastructure.Billing.AppleBillingStore>();
        services.AddSingleton<Juple.Application.Billing.Apple.IAppleJwsVerifier, Juple.Application.Billing.Apple.AppleJwsVerifier>();
        services.AddHttpClient<Juple.Application.Billing.Apple.IAppleStoreServerClient, Juple.Infrastructure.Billing.AppleStoreServerClient>(client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddSingleton<Juple.Infrastructure.Billing.ServiceBusBillingConsumer>();
        services.AddScoped<IAccountDeletionStore, AccountDeletionStore>();
        services.AddScoped<Juple.Application.Users.IAccountTransferGuard, Juple.Infrastructure.Users.ContentTransfer.AccountTransferGuard>();
        services.AddScoped<IEntraIdentityDeletionStore, Juple.Infrastructure.Users.DeleteAccount.EntraIdentityDeletionStore>();
        services.AddScoped<IEntraIdentityDeletionService, Juple.Infrastructure.Users.DeleteAccount.EntraIdentityDeletionService>();
        services.AddScoped<Juple.Application.Billing.ITrialEmailLedger, Juple.Infrastructure.Users.DeleteAccount.TrialEmailLedger>();
        var entraDeletionOptions = configuration.GetSection(EntraAccountDeletionOptions.SectionName).Get<EntraAccountDeletionOptions>() ?? new EntraAccountDeletionOptions();
        services.AddSingleton(entraDeletionOptions);
        if (entraDeletionOptions.Enabled)
        {
            services.AddHttpClient<IEntraIdentityDirectory, Juple.Infrastructure.Users.DeleteAccount.EntraGraphIdentityDirectory>(client => client.Timeout = TimeSpan.FromSeconds(20));
            services.AddHttpClient<Juple.Infrastructure.Users.EntraBackfill.IEntraUserLister, Juple.Infrastructure.Users.EntraBackfill.EntraGraphUserLister>(client => client.Timeout = TimeSpan.FromSeconds(60));
        }
        else
        {
            services.AddSingleton<IEntraIdentityDirectory, Juple.Infrastructure.Users.DeleteAccount.DisabledEntraIdentityDirectory>();
        }

        services.AddScoped<IAccountDeletionBlobCleanupStore, AccountDeletionBlobCleanupStore>();
        services.AddScoped<IBlobCleanupService, BlobCleanupService>();
        services.AddScoped<IInboxEntryStore, ItemStore>();
        services.AddScoped<Juple.Application.Support.ISupportInquiryStore, Juple.Infrastructure.Support.SupportInquiryStore>();
        // Admin Web (api/v1/admin): the grant lookup the Admin policy runs, the dashboard aggregates, the read-only user directory
        // and support-inquiry operations (each change saved together with its audit record).
        services.AddScoped<Juple.Application.Admin.IAdminAccessStore, Juple.Infrastructure.Admin.AdminAccessStore>();
        services.AddScoped<Juple.Application.Admin.IAdminIdentityStore, Juple.Infrastructure.Admin.AdminIdentityStore>();
        services.AddScoped<Juple.Application.Admin.IAdminDashboardStore, Juple.Infrastructure.Admin.AdminDashboardStore>();
        services.AddScoped<Juple.Application.Admin.IAdminUserDirectoryStore, Juple.Infrastructure.Admin.AdminUserDirectoryStore>();
        services.AddScoped<Juple.Application.Admin.IAdminReportStore, Juple.Infrastructure.Admin.AdminReportStore>();
        services.AddScoped<Juple.Application.Admin.IAdminSupportInquiryStore, Juple.Infrastructure.Admin.AdminSupportInquiryStore>();
        services.AddScoped<Juple.Application.Admin.IAdminInquiryWorkflowStore, Juple.Infrastructure.Admin.AdminSupportInquiryStore>();
        services.AddScoped<Juple.Application.Admin.AdminInquiryWorkflowService>();
        // 운영 > 앱 버전: the operator-set build numbers that override the deployed MobileVersionPolicy configuration.
        services.AddScoped<Juple.Application.Admin.IMobileVersionPolicyStore, Juple.Infrastructure.Admin.MobileVersionPolicyStore>();
        services.AddScoped<Juple.Application.Admin.MobileVersionPolicyAdminService>();
        // 대시보드 / 사용자: the three dashboard numbers with their charts, the user table and one person's saving history.
        services.AddScoped<Juple.Application.Admin.IAdminInsightsStore, Juple.Infrastructure.Analytics.AdminInsightsStore>();
        services.AddScoped<Juple.Application.Admin.AdminInsightsService>();
        services.AddScoped<Juple.Application.Admin.IAdminUserLinkStore, Juple.Infrastructure.Admin.AdminUserLinkStore>();
        services.AddScoped<Juple.Application.Admin.AdminUserLinkService>();
        services.AddScoped<Juple.Application.Admin.IAdminAnalyticsStore, Juple.Infrastructure.Analytics.AdminAnalyticsStore>();
        services.AddSingleton(configuration.GetSection("AdminWorkspace").Get<Juple.Application.Admin.AdminWorkspaceOptions>() ?? new());
        services.AddScoped<Juple.Application.Admin.IAdminWorkspaceStore, Juple.Infrastructure.Analytics.AdminWorkspaceStore>();
        services.AddScoped<Juple.Application.Notices.INoticeStore, Juple.Infrastructure.Notices.NoticeStore>();
        services.AddScoped<Juple.Application.Notices.NoticeService>();
        services.AddScoped<Juple.Application.Notices.NoticeTranslationService>();
        // Machine translation for the Admin Web (notices, inquiries). Provider "None" by default: nothing is sent anywhere.
        var translationOptions = configuration.GetSection(Juple.Application.Translation.TranslationOptions.SectionName)
            .Get<Juple.Application.Translation.TranslationOptions>() ?? new();
        if (translationOptions.Validate() is { } translationProblem)
        {
            throw new InvalidOperationException(translationProblem);
        }

        services.AddSingleton(translationOptions);
        if (translationOptions.IsAzure)
        {
            services.AddHttpClient("AzureTranslator", client => client.Timeout = TimeSpan.FromSeconds(20))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
            services.AddScoped<Juple.Application.Translation.ITextTranslator>(sp => new Juple.Infrastructure.Translation.AzureTextTranslator(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("AzureTranslator"),
                translationOptions.AzureTranslator,
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<Juple.Infrastructure.Translation.AzureTextTranslator>>()));
        }
        else
        {
            services.AddSingleton<Juple.Application.Translation.ITextTranslator, Juple.Application.Translation.DisabledTextTranslator>();
        }
        services.AddMemoryCache();
        // Prefer the host's Managed Identity; the standard developer chain is only a fallback
        // when no managed-identity endpoint is available locally. Reuse its token cache.
        var adminManagedIdentityClientId = configuration["AZURE_CLIENT_ID"] ?? Environment.GetEnvironmentVariable("AZURE_CLIENT_ID");
        var adminAzureCredential = new Azure.Identity.ChainedTokenCredential(
            new Azure.Identity.ManagedIdentityCredential(string.IsNullOrWhiteSpace(adminManagedIdentityClientId)
                ? Azure.Identity.ManagedIdentityId.SystemAssigned
                : Azure.Identity.ManagedIdentityId.FromUserAssignedClientId(adminManagedIdentityClientId)),
            new Azure.Identity.DefaultAzureCredential());
        services.AddHttpClient("AdminTelemetry", c => c.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<Juple.Application.Admin.IAdminTelemetrySource>(sp => new Juple.Infrastructure.Analytics.AzureAdminTelemetrySource(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("AdminTelemetry"), adminAzureCredential,
            sp.GetRequiredService<Juple.Application.Admin.AdminWorkspaceOptions>()));
        // Company ledger: no collection/user-content access, no work or ARM calls until explicitly enabled.
        var expenseOptions = configuration.GetSection("Expenses").Get<Juple.Application.Expenses.ExpenseOptions>() ?? new();
        if (expenseOptions.AzureSyncEnabled && !expenseOptions.Enabled)
            throw new InvalidOperationException("Expenses must be enabled before Azure expense synchronization.");
        if (expenseOptions.Enabled)
        {
            foreach (var scope in expenseOptions.AzureScopes) Juple.Application.Expenses.ExpenseRules.ValidateScope(scope);
            if (expenseOptions.AzureScopes.Any(a => expenseOptions.AzureScopes.Any(b => !ReferenceEquals(a, b)
                && b.Scope.StartsWith(a.Scope + "/", StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Overlapping expense scopes would double-count Azure costs.");
            if (expenseOptions.AzureScopes.Select(s => s.Scope.ToLowerInvariant()).Distinct().Count() != expenseOptions.AzureScopes.Count
                || expenseOptions.ClamAvPort is < 1 or > 65535 || expenseOptions.AzureScopes.Count > 20)
                throw new InvalidOperationException("Invalid expense scopes or scanner port.");
        }
        services.AddSingleton(expenseOptions);
        services.AddScoped<Juple.Application.Expenses.IExpenseStore, Juple.Infrastructure.Expenses.ExpenseStore>();
        services.AddScoped<Juple.Application.Expenses.ExpenseService>();
        services.AddScoped<Juple.Application.Expenses.ExpenseSyncService>();
        services.AddScoped<Juple.Application.Expenses.ExpenseEvidenceService>();
        services.AddScoped<Juple.Application.Expenses.IExpenseEvidenceScanner, Juple.Infrastructure.Expenses.ClamAvExpenseScanner>();
        services.AddScoped<Juple.Application.Expenses.IExpenseEvidenceFiles, Juple.Infrastructure.Expenses.ExpenseEvidenceFiles>();
        services.AddHttpClient("ExpenseAzure", client => client.Timeout = TimeSpan.FromSeconds(90))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<Juple.Application.Expenses.IAzureExpenseSource>(sp => new Juple.Infrastructure.Expenses.AzureExpenseSource(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("ExpenseAzure"), adminAzureCredential,
            sp.GetRequiredService<Juple.Application.Expenses.ExpenseOptions>().AzureThrottleMaxWaitSeconds,
            sp.GetRequiredService<Juple.Application.Expenses.ExpenseOptions>().AzureThrottleMaxRetries));
        services.AddScoped<Juple.Application.Expenses.IAzureCostDetailsSource>(sp => new Juple.Infrastructure.Expenses.AzureExpenseSource(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("ExpenseAzure"), adminAzureCredential));
        services.AddScoped<Juple.Application.Expenses.IAzureCostReportStore, Juple.Infrastructure.Expenses.AzureCostReportStore>();
        services.AddScoped<Juple.Application.Analytics.IUserActivityStore, Juple.Infrastructure.Analytics.UserActivityStore>();
        services.AddScoped<Juple.Application.Safety.ISafetyStore, Juple.Infrastructure.Safety.SafetyStore>();
        services.AddScoped<IItemLifecycleStore, ItemStore>();
        services.AddScoped<IItemDetailsStore, ItemStore>();
        services.AddScoped<IItemDetailQueryStore, ItemStore>();
        services.AddScoped<IItemHistoryQueryStore, ItemStore>();
        services.AddScoped<IItemTrashQueryStore, ItemStore>();
        services.AddScoped<IInstagramMetadataCandidateStore, ItemStore>();
        services.AddSingleton<IInstagramMetadataCandidateNormalizer, InstagramMetadataCandidateNormalizer>();
        services.AddScoped<IInstagramMetadataRetryStore, InstagramMetadataRetryStore>();
        services.AddScoped<IInstagramMetadataRetryService, InstagramMetadataRetryService>();
        services.AddScoped<IRecentlyOpenedItemStore, RecentlyOpenedItemStore>();
        services.AddScoped<ICollectionStore, CollectionStore>();
        services.AddScoped<Juple.Application.Collections.ListCollections.ICollectionSearchSuggestionStore, CollectionStore>();
        services.AddScoped<Juple.Infrastructure.Persistence.Warmup.IQueryWarmupSource, Juple.Infrastructure.Persistence.Warmup.HotQueryWarmupSource>();
        services.AddScoped<ICollectionItemStore, CollectionStore>();
        services.AddScoped<Juple.Application.Collections.RemoveItemFromCollection.ICollectionContributedLinkStore, CollectionStore>();
        services.AddScoped<ICollectionWriteTransactions, CollectionWriteTransactions>();
        services.AddScoped<ICollectionManagementStore, CollectionStore>();
        services.AddScoped<Juple.Application.Collections.Public.IPublicCollectionWriteStore, CollectionStore>();
        services.AddScoped<ICollectionShareStore, CollectionShareStore>();
        services.AddScoped<ICollectionShareLinkReader, CollectionShareStore>();
        services.AddScoped<Juple.Application.Collections.ShareLink.ICollectionLinkShareStore, CollectionLinkShareStore>();
        services.AddScoped<Juple.Application.Collections.Submissions.ICollectionLinkSubmissionStore, CollectionLinkSubmissionStore>();
        services.AddScoped<Juple.Application.Collections.Reactions.ICollectionItemReactionStore, CollectionItemReactionStore>();
        services.AddScoped<Juple.Application.Collections.Comments.ICollectionItemCommentStore, CollectionItemCommentStore>();
        services.AddScoped<Juple.Application.Collections.NotificationPreference.ICollectionNotificationPreferenceStore, CollectionNotificationPreferenceStore>();
        services.AddScoped<Juple.Application.Collections.CopyItems.ICollectionItemCopyStore, CollectionItemCopyStore>();
        services.AddScoped<IPublicCollectionShareStore, PublicCollectionStore>();
        services.AddScoped<IPublicShareMembershipStore, PublicShareMembershipStore>();
        services.AddScoped<Juple.Application.Collections.Join.ICollectionJoinStore, CollectionJoinStore>();
        services.AddScoped<ICollectionAccessStore, CollectionAccessStore>();
        services.AddScoped<ICollectionLockStore, CollectionLockStore>();
        services.AddScoped<ICollectionSharePasswordStore, CollectionSharePasswordStore>();
        services.AddScoped<ICollectionLockSettingsStore, CollectionLockSettingsStore>();
        services.AddScoped<ISocialNotificationPublisher, SocialNotificationPublisher>();
        services.AddScoped<IPushDispatchStore, PushDispatchStore>();
        services.AddScoped<Juple.Application.Notifications.Inbox.INotificationInboxStore, NotificationInboxStore>();
        services.AddScoped<INotificationDeliveryStore, NotificationDeliveryStore>();
        AddNotificationPipeline(services, configuration);
        services.AddScoped<ICollectionCollaborationStore, CollectionCollaborationStore>();
        services.AddScoped<IUserDirectoryStore, UserDirectoryStore>();
        services.AddScoped<IUserProfileStore, UserProfileStore>();
        services.AddScoped<Juple.Application.Friends.IFriendStore, Juple.Infrastructure.Friends.FriendStore>();
        services.AddScoped<IPushDeviceRegistrationStore, PushDeviceRegistrationStore>();
        AddPushSender(services, configuration);
        services.AddScoped<IItemImageStore, ItemImageStore>();
        services.AddScoped<IItemImageStorage, ItemImageStore>();
        services.AddScoped<Juple.Application.Collections.SetCollectionIconImage.ICollectionIconImageStorage, ItemImageStore>();
        services.AddScoped<Juple.Application.Users.Profile.IUserProfileImageStorage, ItemImageStore>();

        // The person's own data export (off unless DataExport:Enabled - see DataExportOptions).
        services.AddScoped<Juple.Application.DataExport.IDataExportReader, Juple.Infrastructure.DataExport.DataExportReader>();
        services.AddScoped<Juple.Application.DataExport.IDataExportLinkStore, Juple.Infrastructure.DataExport.DataExportLinkStore>();
        services.AddScoped<Juple.Application.DataExport.IDataExportFileSource, Juple.Infrastructure.DataExport.DataExportBlobFileSource>();
        services.AddScoped<Juple.Application.DataExport.DataExportArchiveWriter>();
        services.AddScoped<Juple.Application.DataExport.IDataExportService, Juple.Application.DataExport.DataExportService>();

        // Construction itself makes no network call, so this does not require a live Blob
        // endpoint at app startup - only whichever caller first resolves
        // BlobServiceClient/BlobContainerClient needs BlobStorage configured.
        services.AddSingleton(_ => BlobServiceClientFactory.Create(configuration));
        services.AddSingleton(serviceProvider =>
        {
            var containerName = configuration["BlobStorage:ContainerName"]
                ?? throw new InvalidOperationException("BlobStorage:ContainerName is required.");
            return serviceProvider.GetRequiredService<BlobServiceClient>()
                .GetBlobContainerClient(containerName);
        });
        // Caches the Production User Delegation Key across requests - must be a Singleton (not
        // Scoped, like ItemImageStore itself) so the key is actually reused instead of being
        // re-fetched from Azure AD/Storage on every request.
        services.AddSingleton<UserDelegationKeyCache>();

        AddUrlMetadataResolver(services, configuration);

        return services;
    }

    /// <summary>
    /// The SSRF-critical part is ConfigurePrimaryHttpMessageHandler's ConnectCallback: it resolves
    /// and validates the target host itself (UrlMetadataConnectGuard) and connects directly to
    /// that validated IP, rather than letting SocketsHttpHandler resolve DNS again on its own at
    /// connect time - the latter would leave a DNS-rebinding gap between "we checked this host is
    /// public" and "the socket actually connects". AllowAutoRedirect is off so UrlMetadataResolver
    /// can count/cap redirects and let each hop re-run this same ConnectCallback instead of
    /// following redirects blindly; UseCookies is off so no state leaks between requests to
    /// different users' URLs. See UrlMetadataResolver's own remarks for the request-level policy
    /// (byte/time budget, content-type gate) this handler does not itself express.
    /// </summary>
    private static void AddUrlMetadataResolver(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IDnsResolver, SystemDnsResolver>();
        var outboundConcurrency = configuration.GetValue<int?>("RequestProtection:MetadataOutboundConcurrency") ?? 4;
        if (outboundConcurrency is < 1 or > 16) throw new InvalidOperationException("RequestProtection:MetadataOutboundConcurrency must be between 1 and 16.");
        services.AddSingleton(new MetadataWorkGate(outboundConcurrency));
        services.AddMemoryCache(options => options.SizeLimit = 500);

        services.AddHttpClient<IUrlMetadataResolver, UrlMetadataResolver>(client =>
            {
                // No domain in the UA string - the production domain is not yet decided (see
                // README's Universal Links section) and must not be guessed here either.
                client.DefaultRequestHeaders.UserAgent.ParseAdd("JupleBot/1.0 (URL metadata preview fetch)");
            })
            // AddHttpClient's default LoggingHttpMessageHandlerBuilderFilter otherwise adds a
            // LogicalHandler/ClientHandler pair that logs "Start/Sending/End processing HTTP
            // request {Method} {Uri}" at Information level for every request - including every
            // manually-followed redirect hop (see AllowAutoRedirect below) - and .NET's built-in
            // header/query redaction does NOT extend to the request path, so a user-saved URL's
            // path (which can itself carry sensitive/identifying content) would otherwise leak
            // into Production logs verbatim. RemoveAllLoggers() (Microsoft.Extensions.Http,
            // confirmed present in this exact package version) strips those two handlers from
            // *only* this named/typed client's pipeline and no global Logging:LogLevel setting is touched - leaving
            // UrlMetadataResolver's own hostname-only LogOutcome as the sole log output for this
            // feature.
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(serviceProvider =>
            {
                var dnsResolver = serviceProvider.GetRequiredService<IDnsResolver>();
                return new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    // Every hop resolves afresh and connects only to a checked address, never a proxy.
                    UseProxy = false,
                    PooledConnectionLifetime = TimeSpan.Zero,
                    UseCookies = false,
                    ConnectTimeout = TimeSpan.FromSeconds(5),
                    ConnectCallback = (context, cancellationToken) =>
                        UrlMetadataConnectGuard.ConnectAsync(dnsResolver, context.DnsEndPoint, async (endpoint, token) =>
                    {
                        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            await socket.ConnectAsync(endpoint, token);
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch
                        {
                            socket.Dispose();
                            throw;
                        }
                    }, cancellationToken),
                };
            });
    }

    /// <summary>
    /// The notification pipeline (see NotificationEventProcessor): the outbox stores and processors
    /// always; the Service Bus fast path only when NotificationPipeline:ServiceBusNamespace is set.
    /// Without it, the API still records every event and the recovery Job (--run-push-dispatch)
    /// processes and delivers them on its schedule - nothing is lost, it is only slower.
    /// </summary>
    private static void AddNotificationPipeline(IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(NotificationPipelineOptions.SectionName).Get<NotificationPipelineOptions>()
            ?? new NotificationPipelineOptions();
        services.AddSingleton(options);
        services.AddScoped<INotificationEventStore, NotificationEventStore>();
        services.AddScoped<IPushDeliveryProcessor, PushDeliveryProcessor>();
        services.AddScoped<INotificationEventProcessor, NotificationEventProcessor>();

        if (string.IsNullOrWhiteSpace(options.ServiceBusNamespace))
        {
            services.AddSingleton<INotificationSignal, NoOpNotificationSignal>();
            services.AddSingleton<IPushDeliveryQueue, NoPushDeliveryQueue>();
            return;
        }

        services.AddSingleton<ServiceBusNotificationTransport>();
        // The API's signal: a non-blocking hand-off to a bounded in-process channel; the pump (hosted by
        // the HTTP API only) sends to Service Bus in the background - never on a request's path.
        services.AddSingleton<NotificationSignalChannel>();
        services.AddSingleton<INotificationSignal, ChannelNotificationSignal>();
        services.AddSingleton<INotificationSignalSender, ServiceBusSignalSender>();
        services.AddSingleton<NotificationSignalPump>();
        services.AddSingleton<IPushDeliveryQueue, ServiceBusPushDeliveryQueue>();
        services.AddSingleton<ServiceBusNotificationConsumer>();
    }

    /// <summary>
    /// Firebase:ServiceAccountKeyJson is a Firebase project's FCM v1 server credential (see
    /// FirebaseCloudMessagingSender) - entirely separate from Mobile's google-services.json (a
    /// client-side app config, not a secret) and never stored in this repo. Sourced from
    /// dotnet user-secrets locally, a Container Apps secret env var in Azure - see README.
    ///
    /// A genuinely absent credential registers NotConfiguredPushSender - an explicit, honest choice
    /// for "no Push transport configured in this environment" (every send is still recorded as a
    /// real Failed delivery; see that class's own remarks), never a silent behavior change. A
    /// *present but malformed* credential is different: CredentialFactory.FromJson below throws, and
    /// that exception is deliberately left to propagate and fail Backend startup outright - mirrors
    /// PublicCollectionCursor:EncryptionKey's own fail-fast convention - rather than silently
    /// degrading to NotConfiguredPushSender because of what would actually be a configuration bug.
    /// </summary>
    private static void AddPushSender(IServiceCollection services, IConfiguration configuration)
    {
        // Android: FCM v1 through the Firebase Admin SDK - unchanged.
        var serviceAccountKeyJson = configuration["Firebase:ServiceAccountKeyJson"];
        var fcmConfigured = !string.IsNullOrWhiteSpace(serviceAccountKeyJson);
        if (fcmConfigured)
        {
            const string FirebaseAppName = "juple-push-sender";
            var firebaseApp = FirebaseApp.GetInstance(FirebaseAppName) ?? FirebaseApp.Create(
                // Only a service-account key is accepted (the deprecated GoogleCredential.FromJson took any credential type, which
                // Google flags as a risk for JSON that is not fully trusted) - the same factory GooglePlayClient uses.
                new AppOptions { Credential = CredentialFactory.FromJson<ServiceAccountCredential>(serviceAccountKeyJson).ToGoogleCredential() },
                FirebaseAppName);
            services.AddSingleton(firebaseApp);
            services.AddScoped<FirebaseCloudMessagingSender>();
        }

        // iOS: APNs HTTP/2 with a provider JWT (see ApnsOptions). Half a configuration stops the process here, naming the setting.
        var apnsOptions = configuration.GetSection(ApnsOptions.SectionName).Get<ApnsOptions>() ?? new ApnsOptions();
        if (apnsOptions.Validate() is { } apnsError)
        {
            throw new InvalidOperationException(apnsError);
        }

        if (apnsOptions.IsConfigured)
        {
            services.AddSingleton(apnsOptions);
            services.AddSingleton<ApnsProviderTokenSource>();
            services.AddHttpClient(ApnsPushSender.HttpClientName, client =>
                {
                    client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
                    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
                    // ApnsPushSender enforces its own per-send timeout; this is only a backstop.
                    client.Timeout = TimeSpan.FromSeconds(60);
                })
                // The device token is part of the URL path, which HttpClient's header/query redaction does not protect.
                // Remove only this client's HTTP loggers (including scopes/Trace headers) instead of relying on
                // configurable level filters for secrecy. ApnsPushSender keeps safe Warning/Error diagnostics.
                .RemoveAllLoggers()
                // Apple asks providers to keep their HTTP/2 connections open and reuse them: the pooled connection ages out on its own
                // schedule instead of IHttpClientFactory's default 2-minute handler recycling.
                .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    PooledConnectionLifetime = TimeSpan.FromHours(1),
                    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(30),
                    EnableMultipleHttp2Connections = true,
                });
            services.AddScoped<ApnsPushSender>();
        }

        services.AddScoped<IPushSender>(serviceProvider => new PlatformPushSender(
            fcmConfigured ? serviceProvider.GetRequiredService<FirebaseCloudMessagingSender>() : new NotConfiguredPushSender(),
            apnsOptions.IsConfigured ? serviceProvider.GetRequiredService<ApnsPushSender>() : new NotConfiguredPushSender(),
            serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PlatformPushSender>>()));
    }
}
