using System.Data;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json.Serialization;
using Azure.Identity;
using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using Infrastructure;
using Infrastructure.Extensions;
using Infrastructure.HealthChecks;
using Infrastructure.Hubs;
using Infrastructure.Logging;
using Infrastructure.Models;
using Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using MongoDB.Driver;
using Npgsql;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using StackExchange.Redis;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    string elasticsearchUsername = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchUsername),
        elasticsearchPassword = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchPassword),
        alertRecipientEmail = builder.Configuration.GetRequired<string>(SettingKeys.AlertRecipientEmail),
        infrastructureClientId = builder.Configuration.GetRequired<string>(SettingKeys.InfrastructureClientId),
        infrastructureClientSecret = builder.Configuration.GetRequired<string>(SettingKeys.InfrastructureClientSecret);
    var oidcAuthority = builder.Configuration.GetRequired<Uri>(SettingKeys.OidcAuthority);
    IConfigurationSection monitoringOptionsSection = builder.Configuration.GetRequiredSection(nameof(MonitoringOptions)),
        serviceEndpointOptionsSection = builder.Configuration.GetRequiredSection(nameof(ServiceEndpointOptions)),
        sqlConnectionStringBuilderSection = builder.Configuration.GetRequiredSection(nameof(SqlConnectionStringBuilder)),
        postgreSqlConnectionStringBuilderSection = builder.Configuration.GetRequiredSection(nameof(NpgsqlConnectionStringBuilder));
    var sqlConnectionStringBuilder = sqlConnectionStringBuilderSection.Get<SqlConnectionStringBuilder>() ?? throw new InvalidOperationException($"Invalid '{nameof(SqlConnectionStringBuilder)}' configuration.");
    var postgreSqlConnectionStringBuilder = postgreSqlConnectionStringBuilderSection.Get<NpgsqlConnectionStringBuilder>() ?? throw new InvalidOperationException($"Invalid '{nameof(NpgsqlConnectionStringBuilder)}' configuration.");
    var telemetryOptions = builder.Configuration.GetRequiredSection(nameof(TelemetryOptions)).Get<TelemetryOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(TelemetryOptions)}' configuration.");
    var redisHost = builder.Configuration.GetRequired<string>(SettingKeys.RedisHost);
    var redisPort = builder.Configuration.GetRequired<int>(SettingKeys.RedisPort);
    var redisSsl = builder.Configuration.GetRequired<bool>(SettingKeys.RedisSsl);
    var redisEndpoint = new DnsEndPoint(redisHost, redisPort);
    var configurationOptions = new ConfigurationOptions
    {
        Ssl = redisSsl,
        EndPoints = [redisEndpoint],
        AbortOnConnectFail = false
    };
    configurationOptions.Password = builder.Configuration.GetRequired<string>(SettingKeys.RedisPassword);
    string mongoDatabaseName = builder.Configuration.GetRequired<string>(SettingKeys.MongoDatabaseName),
        mongoServerHost = builder.Configuration.GetRequired<string>(SettingKeys.MongoServerHost);
    var mongoServerPort = builder.Configuration.GetRequired<int>(SettingKeys.MongoServerPort);
    var mongoUseTls = builder.Configuration.GetRequired<bool>(SettingKeys.MongoUseTls);
    var mongoSettings = new MongoClientSettings
    {
        Server = new MongoServerAddress(mongoServerHost, mongoServerPort),
        UseTls = mongoUseTls
    };
    var mongoDbUsername = builder.Configuration.GetRequired<string>(SettingKeys.MongoDbUsername);
    var mongoDbPassword = builder.Configuration.GetRequired<string>(SettingKeys.MongoDbPassword);
    mongoSettings.Credential = MongoCredential.CreateCredential(mongoDatabaseName, mongoDbUsername, mongoDbPassword);
    postgreSqlConnectionStringBuilder.Username = builder.Configuration.GetRequired<string>(SettingKeys.PostgreSqlUserId);
    postgreSqlConnectionStringBuilder.Password = builder.Configuration.GetRequired<string>(SettingKeys.PostgreSqlPassword);
    if (builder.Environment.IsProduction())
    {
        var defaultAzureCredentialOptionsSection = builder.Configuration.GetRequiredSection(nameof(DefaultAzureCredentialOptions));
        var defaultAzureCredentialOptions = defaultAzureCredentialOptionsSection.Get<DefaultAzureCredentialOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(DefaultAzureCredentialOptions)}' section.");
        var tokenCredential = new DefaultAzureCredential(defaultAzureCredentialOptions);
        Uri blobUri = builder.Configuration.GetRequired<Uri>(SettingKeys.BlobUri),
            dataProtectionKeyIdentifier = builder.Configuration.GetRequired<Uri>(SettingKeys.DataProtectionKeyIdentifier),
            elasticsearchNode = builder.Configuration.GetRequired<Uri>(SettingKeys.ElasticsearchNode);
        string applicationName = builder.Configuration.GetRequired<string>(SettingKeys.WebsiteSiteName),
            serviceBusNamespace = builder.Configuration.GetRequired<string>(SettingKeys.ServiceBusNamespace);
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options => options.Filter = context => !context.Request.Path.StartsWithSegments(EndpointRoutes.Health, StringComparison.OrdinalIgnoreCase) && !context.Request.Path.StartsWithSegments(EndpointRoutes.Ping, StringComparison.OrdinalIgnoreCase));
        builder.Logging.AddOpenTelemetry(openTelemetryLoggerOptions =>
        {
            openTelemetryLoggerOptions.IncludeFormattedMessage = true;
            openTelemetryLoggerOptions.IncludeScopes = true;
        });
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider)
                .Enrich.WithProperty(nameof(IHostEnvironment.ApplicationName), applicationName)
                .WriteTo.Elasticsearch(
                    [elasticsearchNode],
                    elasticsearchSinkOptions =>
                    {
                        elasticsearchSinkOptions.DataStream = new DataStreamName(HostingConstants.LogDataStreamType, HostingConstants.LogDataStreamDataset, nameof(Infrastructure));
                        elasticsearchSinkOptions.BootstrapMethod = BootstrapMethod.Failure;
                        elasticsearchSinkOptions.TextFormatting.MapCustom = (ecsDocument, _) =>
                        {
                            ecsDocument.Service ??= new Elastic.CommonSchema.Service();
                            ecsDocument.Service.Name = applicationName;
                            return ecsDocument;
                        };
                    },
                    transportConfiguration =>
                    {
                        var header = new BasicAuthentication(elasticsearchUsername, elasticsearchPassword);
                        transportConfiguration.Authentication(header);
                    }))
            .AddOpenTelemetry()
            .ConfigureResource(resourceBuilder => resourceBuilder
                .AddService(applicationName, null, typeof(Program).Assembly.GetName().Version?.ToString() ?? HostingConstants.UnversionedAssembly)
                .AddAttributes(new Dictionary<string, object>
                {
                    [HostingConstants.DeploymentEnvironmentAttribute] = builder.Environment.EnvironmentName.ToLowerInvariant()
                }))
            .WithMetrics(meterProviderBuilder => meterProviderBuilder
                .AddMeter(HostingConstants.HostingMeterName)
                .AddMeter(Telemetry.Metrics.MeterName)
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .WithTracing(tracerProviderBuilder => tracerProviderBuilder
                .SetSampler(new AlwaysOnSampler())
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSqlClientInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .Services
            .AddDataProtection()
            .SetApplicationName(applicationName)
            .PersistKeysToAzureBlobStorage(blobUri, tokenCredential)
            .ProtectKeysWithAzureKeyVault(dataProtectionKeyIdentifier, tokenCredential).Services
            .AddAzureClients(azureClientFactoryBuilder =>
            {
                azureClientFactoryBuilder.UseCredential(tokenCredential);
                azureClientFactoryBuilder.AddServiceBusClientWithNamespace(serviceBusNamespace).WithName(AlertService.ServiceBusClientName);
            });
    }
    else
    {
        var serviceBusConnectionString = builder.Configuration.GetRequired<string>(SettingKeys.ServiceBusConnectionString);
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider))
            .AddDataProtection()
            .UseEphemeralDataProtectionProvider().Services
            .AddAzureClients(azureClientFactoryBuilder =>
            {
                azureClientFactoryBuilder.AddServiceBusClient(serviceBusConnectionString).WithName(AlertService.ServiceBusClientName);
            });
    }

    builder.Services
        .Configure<MonitoringOptions>(monitoringOptionsSection)
        .Configure<AlertOptions>(alertOptions => alertOptions.RecipientEmail = alertRecipientEmail)
        .Configure<ServiceEndpointOptions>(serviceEndpointOptionsSection)
        .AddHttpClient<IisHttpsHealthCheck>().Services
        .AddHttpClient<ElasticsearchHealthCheck>(httpClient =>
        {
            var inArray = UTF8.GetBytes($"{elasticsearchUsername}:{elasticsearchPassword}");
            var credentials = System.Convert.ToBase64String(inArray);
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(HostingConstants.BasicScheme, credentials);
        }).Services
        .AddHttpClient<KibanaHealthCheck>(httpClient =>
        {
            var credentials = System.Convert.ToBase64String(UTF8.GetBytes($"{elasticsearchUsername}:{elasticsearchPassword}"));
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(HostingConstants.BasicScheme, credentials);
        }).Services
        .AddHttpClient<PlexHealthCheck>().Services
        .AddHttpClient<HomeAssistantHealthCheck>().Services
        .AddHttpClient<UptimeKumaHealthCheck>().Services
        .AddHttpClient<GrafanaHealthCheck>().Services
        .AddHttpClient<IdentityHealthCheck>().Services
        .AddHttpClient<ManualsHealthCheck>().Services
        .AddHttpClient<InventoryHealthCheck>().Services
        .AddHttpClient<ProductsHealthCheck>().Services
        .AddHttpClient<ChurchesHealthCheck>().Services
        .AddHttpClient<DirectoryHealthCheck>().Services
        .AddHttpClient<CuratorHealthCheck>().Services
        .AddHttpClient<LibrarianHealthCheck>().Services
        .AddHttpClient<SentinelHealthCheck>().Services
        .AddKeyedTransient<Func<IDbConnection>>(HostingConstants.SqlServerConnection, (_, _) => () => new SqlConnection(sqlConnectionStringBuilder.ConnectionString))
        .AddKeyedTransient<Func<IDbConnection>>(HostingConstants.PostgreSqlConnection, (_, _) => () => new NpgsqlConnection(postgreSqlConnectionStringBuilder.ConnectionString))
        .AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(configurationOptions))
        .AddSingleton<IMongoClient>(_ => new MongoClient(mongoSettings))
        .AddTransient<Func<TcpClient>>(_ => () => new TcpClient())
        .AddHealthChecks()
        .AddCheck<IisHttpsHealthCheck>(HealthCheckNames.IisHttps, tags: [HealthCheckTags.Iis])
        .AddCheck<SqlServerHealthCheck>(HealthCheckNames.SqlServer, tags: [HealthCheckTags.Database])
        .AddCheck<ElasticsearchHealthCheck>(HealthCheckNames.Elasticsearch, tags: [HealthCheckTags.Search])
        .AddCheck<KibanaHealthCheck>(HealthCheckNames.Kibana, tags: [HealthCheckTags.Analytics])
        .AddCheck<PlexHealthCheck>(HealthCheckNames.Plex, tags: [HealthCheckTags.Media])
        .AddCheck<HomeAssistantHealthCheck>(HealthCheckNames.HomeAssistant, tags: [HealthCheckTags.Home])
        .AddCheck<UptimeKumaHealthCheck>(HealthCheckNames.UptimeKuma, tags: [HealthCheckTags.Monitoring])
        .AddCheck<GrafanaHealthCheck>(HealthCheckNames.Grafana, tags: [HealthCheckTags.Monitoring])
        .AddCheck<AlloyHealthCheck>(HealthCheckNames.Alloy, tags: [HealthCheckTags.Monitoring])
        .AddCheck<YawcamHealthCheck>(HealthCheckNames.Yawcam, tags: [HealthCheckTags.Surveillance])
        .AddCheck<WMSvcHealthCheck>(HealthCheckNames.WmSvc, tags: [HealthCheckTags.Service])
        .AddCheck<RedisHealthCheck>(HealthCheckNames.Redis, tags: [HealthCheckTags.Cache])
        .AddCheck<MongoDbHealthCheck>(HealthCheckNames.MongoDb, tags: [HealthCheckTags.Database])
        .AddCheck<PostgreSqlHealthCheck>(HealthCheckNames.PostgreSql, tags: [HealthCheckTags.Database])
        .AddCheck<IdentityHealthCheck>(HealthCheckNames.Identity, tags: [HealthCheckTags.Service])
        .AddCheck<ManualsHealthCheck>(HealthCheckNames.Manuals, tags: [HealthCheckTags.Service])
        .AddCheck<InventoryHealthCheck>(HealthCheckNames.Inventory, tags: [HealthCheckTags.Service])
        .AddCheck<ProductsHealthCheck>(HealthCheckNames.Products, tags: [HealthCheckTags.Service])
        .AddCheck<ChurchesHealthCheck>(HealthCheckNames.Churches, tags: [HealthCheckTags.Service])
        .AddCheck<DirectoryHealthCheck>(HealthCheckNames.Directory, tags: [HealthCheckTags.Service])
        .AddCheck<CuratorHealthCheck>(HealthCheckNames.Curator, tags: [HealthCheckTags.Service])
        .AddCheck<LibrarianHealthCheck>(HealthCheckNames.Librarian, tags: [HealthCheckTags.Service])
        .AddCheck<SentinelHealthCheck>(HealthCheckNames.Sentinel, tags: [HealthCheckTags.Service]).Services
        .AddSignalR()
        .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter())).Services
        .AddSingleton<IAlertService, AlertService>()
        .AddSingleton(Options.Create(telemetryOptions))
        .AddSingleton<Telemetry>()
        .AddSingleton<HealthMonitorService>()
        .AddSingleton<IHealthMonitorService>(sp => sp.GetRequiredService<HealthMonitorService>())
        .AddHostedService(sp => sp.GetRequiredService<HealthMonitorService>())
        .AddHttpClient<KeepaliveService>().Services
        .AddHostedService<KeepaliveService>()
        .AddControllers().Services
        .AddRazorPages()
        .Services
        .AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            options.DefaultSignOutScheme = OpenIdConnectDefaults.AuthenticationScheme;
        })
        .AddCookie()
        .AddOpenIdConnect(options =>
        {
            options.Authority = oidcAuthority.ToString();
            options.ClientId = infrastructureClientId;
            options.ClientSecret = infrastructureClientSecret;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.SaveTokens = false;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.MapInboundClaims = false;
            options.Scope.Add(AuthorizationPolicies.InfrastructureIdentityScope);
            options.ClaimActions.MapJsonKey(AuthorizationPolicies.RoleClaimType, AuthorizationPolicies.RoleClaimType);
            options.TokenValidationParameters.RoleClaimType = AuthorizationPolicies.RoleClaimType;
            if (!builder.Environment.IsProduction())
            {
                options.Events = new OpenIdConnectEvents
                {
                    OnRedirectToIdentityProvider = context =>
                    {
                        context.ProtocolMessage.RedirectUri = context.HttpContext.ListeningAddressUri(options.CallbackPath)?.AbsoluteUri
                            ?? context.ProtocolMessage.RedirectUri;
                        return Task.CompletedTask;
                    },
                    OnRedirectToIdentityProviderForSignOut = context =>
                    {
                        context.ProtocolMessage.PostLogoutRedirectUri = context.HttpContext.ListeningAddressUri(options.SignedOutCallbackPath)?.AbsoluteUri
                            ?? context.ProtocolMessage.PostLogoutRedirectUri;
                        return Task.CompletedTask;
                    }
                };
            }
        }).Services
        .AddAuthorization(AuthorizationPolicies.RequireViewerByDefault);

    var app = builder.Build();
    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = RequestLogLevel.Of;
        options.EnrichDiagnosticContext = (diagnosticContext, _) =>
        {
            if (Activity.Current is null)
            {
                return;
            }

            diagnosticContext.Set(nameof(Activity.TraceId), Activity.Current.TraceId.ToString());
            diagnosticContext.Set(nameof(Activity.SpanId), Activity.Current.SpanId.ToString());
        };
    });
    if (app.Environment.IsDevelopment())
    {
        app.UseDeveloperExceptionPage();
    }
    else
    {
        app.UseHsts();
    }

    app.UseHttpsRedirection();
    app.UseAuthentication();
    app.Use((ctx, next) =>
    {
        CallerTrace.Tag(Activity.Current, ctx.User);
        return next(ctx);
    });
    app.UseAuthorization();
    app.MapHealthChecks(EndpointRoutes.Health, new HealthCheckOptions { Predicate = _ => false }).DisableHttpMetrics();
    app.MapGet(EndpointRoutes.Ping, () => Results.Ok()).DisableHttpMetrics();
    app.MapStaticAssets();
    app.MapControllers();
    app.MapRazorPages();
    app.MapHub<HealthHub>(EndpointRoutes.HealthHub).DisableHttpMetrics();
    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, HostingConstants.TerminatedUnexpectedly);
}
finally
{
    await Log.CloseAndFlushAsync();
}
