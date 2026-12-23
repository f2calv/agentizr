using CasCap.Constants;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace CasCap;

public static partial class AppHost
{
    private static bool AddWebApi(
        WebApplicationBuilder builder,
        HashSet<string> enabledFeatures
    )
    {
        if (!enabledFeatures.Contains(FeatureNames.Agentizr))
            return false;

        AddApiServices(builder.Services);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddOptionsWithValidateOnStart<AdministrationConfig>()
            .BindConfiguration(AdministrationConfig.ConfigurationSectionName)
            .ValidateDataAnnotations();

        var authenticationConfig = builder.Configuration
            .GetSection(TenantAuthenticationConfig.ConfigurationSectionName)
            .Get<TenantAuthenticationConfig>() ?? new TenantAuthenticationConfig();
        builder.Services.AddOptionsWithValidateOnStart<TenantAuthenticationConfig>()
            .BindConfiguration(TenantAuthenticationConfig.ConfigurationSectionName)
            .ValidateDataAnnotations()
            .Validate(
                config => !config.Enabled
                    || AgentRuntimeAuthorization.HasValidTenantCallers(config.TenantCallers),
                "Tenant caller mappings must contain unique, non-empty caller identifiers for non-empty tenants.");

        if (!authenticationConfig.Enabled)
        {
            if (!builder.Environment.IsDevelopment())
                throw new InvalidOperationException("JWT tenant authentication is required outside Development.");
            return false;
        }

        if (string.IsNullOrWhiteSpace(authenticationConfig.Authority)
            || string.IsNullOrWhiteSpace(authenticationConfig.Audience))
            throw new InvalidOperationException("JWT tenant authentication requires Authority and Audience.");

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authenticationConfig.Authority;
                options.Audience = authenticationConfig.Audience;
                options.RequireHttpsMetadata = authenticationConfig.HttpsMetadataRequired;
                options.MapInboundClaims = false;
            });
        return true;
    }

    private static void AddApiServices(IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddExceptionHandler<AgentSessionConflictHandler>();
        services.AddHealthChecks();
        services.AddScoped<AgentPublicNames>();
        services.AddControllers(options =>
        {
            options.Filters.Add<Filters.AgentNameFilter>();
            options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
        })
            .AddApplicationPart(typeof(Controllers.AgentRuntimeController).Assembly);
        services.AddScoped<AgentRuntimeApiService>();
        services.AddScoped(services => new AgentDefinitionApiService(
            services.GetRequiredService<AgentDefinitionAdministrationService>(),
            services.GetRequiredService<EvaluationPreviewService>(),
            services.GetRequiredService<AgentDefinitionComparisonService>()));
        services.AddSingleton<AdministrationAccessService>();
        services.AddSingleton<IAuthorizationHandler, AppAdministratorAuthorizationHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdministrationAuthorizationResultHandler>();
        services.AddScoped(services => new AdministrationApiService(
            services.GetRequiredService<IOptions<AgentDefinitionPolicyConfig>>(),
            services.GetRequiredService<IOptions<AgentRuntimeConfig>>(),
            services.GetRequiredService<IOptions<DatabaseConfig>>(),
            services.GetRequiredService<AdministrationAccessService>(),
            services.GetRequiredService<AgentDefinitionAdministrationService>(),
            services.GetRequiredService<EvaluationPreviewService>(),
            services.GetRequiredService<AgentDefinitionComparisonService>()));
        services.AddAuthorization();
        services.AddOptions<AuthorizationOptions>().Configure<IOptions<TenantAuthenticationConfig>>(ConfigureMachinePolicies);
        services.AddOptions<AuthorizationOptions>().Configure<IOptions<AdministrationConfig>>(ConfigureAdministrationPolicies);
    }

    private static void ConfigureMachinePolicies(
        AuthorizationOptions options,
        IOptions<TenantAuthenticationConfig> tenantAuthenticationConfig
    )
    {
        // Machine policies authenticate bearer tokens only, never the administration cookie, so a browser's ambient
        // credential cannot reach them and they need no antiforgery token. Without tenant authentication no bearer
        // scheme exists and Development opens these endpoints anonymously instead.
        void AddMachinePolicy(string name, string permission, bool requireActor = false) =>
            options.AddPolicy(name, policy =>
            {
                if (tenantAuthenticationConfig.Value.Enabled)
                    policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => AgentRuntimeAuthorization.HasPermission(context.User, permission));
                if (requireActor)
                    policy.RequireAssertion(context => AgentRuntimeAuthorization.HasActorIdentifier(context.User));
            });

        AddMachinePolicy(AgentRuntimePolicies.Execute, AgentRuntimePermissions.Execute);
        AddMachinePolicy(AgentRuntimePolicies.DefinitionRead, AgentRuntimePermissions.DefinitionRead);
        AddMachinePolicy(AgentRuntimePolicies.DefinitionPublish, AgentRuntimePermissions.DefinitionPublish, requireActor: true);
        AddMachinePolicy(AgentRuntimePolicies.DefinitionActivate, AgentRuntimePermissions.DefinitionActivate, requireActor: true);
        AddMachinePolicy(AgentRuntimePolicies.Realtime, AgentRuntimePermissions.Realtime);
        AddMachinePolicy(AgentRuntimePolicies.KnowledgeSearch, AgentRuntimePermissions.KnowledgeSearch);
        options.AddPolicy(AgentRuntimePolicies.Discovery, policy =>
        {
            if (tenantAuthenticationConfig.Value.Enabled)
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(context =>
                AgentRuntimeAuthorization.HasPermission(context.User, AgentRuntimePermissions.Execute)
                || AgentRuntimeAuthorization.HasPermission(context.User, AgentRuntimePermissions.Realtime));
        });
    }

    private static void ConfigureAdministrationPolicies(
        AuthorizationOptions options,
        IOptions<AdministrationConfig> administrationConfig
    )
    {
        options.AddPolicy(AdministrationPolicies.AppAdministrator, policy =>
        {
            // Only the administration cookie counts; machine bearer tokens never grant administration.
            if (administrationConfig.Value.Enabled)
                policy.AddAuthenticationSchemes(AdministrationAuthenticationSchemes.Cookie);
            policy.AddRequirements(new AppAdministratorRequirement());
        });
        options.AddPolicy(AdministrationPolicies.AuthenticatedDocumentReviewer, policy =>
        {
            if (administrationConfig.Value.Enabled)
                policy.AddAuthenticationSchemes(AdministrationAuthenticationSchemes.Cookie);
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(_ => administrationConfig.Value.Enabled);
        });
    }
}
