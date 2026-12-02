using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using Umbraco.Cms.Api.Common.Security;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Web.Common.ApplicationBuilder;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>
/// Wires the hosted MCP worker auth glue into Umbraco: registers the configured
/// workers as OpenIddict clients, installs the cold-start SSO short-circuit
/// (Cloud mode only), and swaps the built-in login-token-revocation for an
/// MCP-aware one. Driven by the <c>HostedMcp</c> configuration section. When
/// disabled, the only thing it does is remove previously registered MCP clients
/// (see <see cref="RemoveHostedMcpClientsHandler"/>).
/// </summary>
public sealed class HostedMcpComposer : IComposer
{
    // The internal built-in handler we replace on the UserLoginSuccess path.
    // Matched by simple name (resilient to namespace changes); full name is kept
    // for diagnostics.
    private const string BuiltInRevokeHandlerTypeName =
        "RevokeUserAuthenticationTokensNotificationHandler";
    private const string BuiltInRevokeHandlerFullName =
        "Umbraco.Cms.Api.Management.Handlers.RevokeUserAuthenticationTokensNotificationHandler";

    public void Compose(IUmbracoBuilder builder)
    {
        ILogger logger = builder.BuilderLoggerFactory.CreateLogger<HostedMcpComposer>();

        HostedMcpOptions options =
            builder.Config.GetSection(HostedMcpOptions.SectionName).Get<HostedMcpOptions>()
            ?? new HostedMcpOptions();

        builder.Services.Configure<HostedMcpOptions>(
            builder.Config.GetSection(HostedMcpOptions.SectionName));

        // Registered even when disabled: the products endpoint (found by assembly
        // scanning, not by this composer) depends on the mode resolver.
        builder.Services.AddSingleton<CloudAliasProvider>();
        builder.Services.AddSingleton<HostedMcpModeResolver>();

        if (!options.Enabled)
        {
            // Disabled is a kill switch, not just "stop registering": clients
            // from an earlier enabled startup would otherwise stay in the
            // database and keep issuing tokens. Remove them on startup.
            logger.LogInformation(
                "[HostedMcp] Disabled via configuration; removing any registered MCP clients on startup.");
            builder.AddNotificationAsyncHandler<UmbracoApplicationStartingNotification,
                RemoveHostedMcpClientsHandler>();
            return;
        }

        builder.Services.AddSingleton<ProtectedMcpApplicationStore>();
        builder.Services.AddSingleton<HostedMcpAliasReconciler>();

        // Register the OAuth clients on startup (baseline: all known aliases).
        builder.AddNotificationAsyncHandler<UmbracoApplicationStartingNotification,
            RegisterHostedMcpClientsHandler>();

        // Runtime narrowing: on the first request served on a recognised
        // {siteId}.{region}.umbraco.io host, narrow the callbacks to that
        // environment — ground truth, immune to how DOTNET_ENVIRONMENT is set.
        RegisterAliasNarrowingMiddleware(builder);

        // Explain, with a short HTML page, an authorize request for a hosted
        // MCP client that isn't registered on this site (Cloud mode only).
        RegisterUnknownClientPageMiddleware(builder);

        // Cold-start SSO short-circuit on the back-office cookie scheme.
        // Registered unconditionally; it no-ops itself at request time outside
        // Cloud mode (see McpExternalLoginShortCircuitCookieOptions).
        builder.Services.AddSingleton<IPostConfigureOptions<CookieAuthenticationOptions>,
            McpExternalLoginShortCircuitCookieOptions>();

        // Surgical concurrent-login carve-out: drop the built-in
        // UserLoginSuccess revoke registration and add our MCP-aware one.
        // The UserSaved / UserDeleted registrations of the built-in handler are
        // deliberately left intact (disable/delete still revokes MCP tokens).
        RemoveBuiltInLoginRevokeHandler(builder, logger);
        builder.AddNotificationAsyncHandler<UserLoginSuccessNotification,
            McpAwareRevokeOnLoginHandler>();
    }

    private static void RegisterAliasNarrowingMiddleware(IUmbracoBuilder builder)
    {
        builder.Services.Configure<UmbracoPipelineOptions>(options =>
            options.AddFilter(new UmbracoPipelineFilter("HostedMcpAliasNarrowing")
            {
                PrePipeline = app => app.Use(async (context, next) =>
                {
                    string? siteId = HostedMcpAliasReconciler.ExtractSiteId(context.Request.Host.Host);
                    if (siteId is not null)
                    {
                        HostedMcpAliasReconciler reconciler =
                            context.RequestServices.GetRequiredService<HostedMcpAliasReconciler>();
                        IOpenIddictApplicationManager applicationManager =
                            context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();

                        await reconciler.EnsureNarrowedAsync(siteId, applicationManager, context.RequestAborted);
                    }

                    await next();
                })
            }));
    }

    private static void RegisterUnknownClientPageMiddleware(IUmbracoBuilder builder)
    {
        builder.Services.Configure<UmbracoPipelineOptions>(options =>
            options.AddFilter(new UmbracoPipelineFilter("HostedMcpUnknownClientPage")
            {
                PrePipeline = app => app.Use(async (context, next) =>
                {
                    if (!context.Request.Path.Equals(
                            Paths.BackOfficeApi.AuthorizationEndpoint, StringComparison.OrdinalIgnoreCase))
                    {
                        await next();
                        return;
                    }

                    string? clientId = context.Request.Query["client_id"].FirstOrDefault();
                    if (!HostedMcpUnknownClientPage.IsHostedPattern(clientId)
                        || context.RequestServices.GetRequiredService<HostedMcpModeResolver>().Resolve()
                            != HostedMcpMode.Cloud)
                    {
                        await next();
                        return;
                    }

                    IOpenIddictApplicationManager applicationManager =
                        context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
                    if (await applicationManager.FindByClientIdAsync(clientId!, context.RequestAborted) is not null)
                    {
                        await next();
                        return;
                    }

                    HostedMcpOptions hostedOptions =
                        context.RequestServices.GetRequiredService<IOptions<HostedMcpOptions>>().Value;
                    UnknownClientDecision decision = HostedMcpUnknownClientPage.Decide(
                        clientId, hostedOptions, InstalledProductDetector.IsInstalled);
                    string? html = HostedMcpUnknownClientPage.RenderHtml(decision);
                    if (html is null)
                    {
                        await next();
                        return;
                    }

                    // Anonymous endpoint: log at Information and only catalog values (outcome and
                    // product key), never the request's client_id, so it can't be used to flood
                    // or write arbitrary text into the site's logs.
                    context.RequestServices.GetRequiredService<ILogger<HostedMcpComposer>>().LogInformation(
                        "[HostedMcp] Authorize request for an unregistered hosted MCP client ({Outcome}, product {Product}); served the explanation page.",
                        decision.Outcome, decision.Product?.Key ?? "unknown");

                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    context.Response.ContentType = "text/html; charset=utf-8";
                    context.Response.Headers.CacheControl = "no-store";
                    await context.Response.WriteAsync(html, context.RequestAborted);
                })
            }));
    }

    private static void RemoveBuiltInLoginRevokeHandler(IUmbracoBuilder builder, ILogger logger)
    {
        // Match by simple type name (not full name) so a namespace change in the
        // CMS doesn't silently defeat removal.
        List<ServiceDescriptor> toRemove = builder.Services
            .Where(d => d.ServiceType == typeof(INotificationAsyncHandler<UserLoginSuccessNotification>)
                && d.ImplementationType?.Name == BuiltInRevokeHandlerTypeName)
            .ToList();

        // Fail closed: if we can't remove the built-in handler, it would run
        // alongside ours and revoke the very MCP tokens we spare — silently
        // breaking sessions AND bypassing the safeguard. Better to stop startup
        // with a clear message than ship a false sense of protection.
        if (toRemove.Count == 0)
        {
            throw new InvalidOperationException(
                $"[HostedMcp] Could not find the built-in '{BuiltInRevokeHandlerFullName}' registration "
                + "for UserLoginSuccess to replace. This Umbraco version is not compatible with "
                + "Umbraco.Mcp.HostedAuth: without removing it, backoffice logins would revoke live "
                + "MCP sessions. Upgrade the package or pin a supported CMS version.");
        }

        foreach (ServiceDescriptor descriptor in toRemove)
        {
            builder.Services.Remove(descriptor);
        }

        logger.LogInformation(
            "[HostedMcp] Replaced built-in UserLoginSuccess token-revocation with MCP-aware handler.");
    }
}
