using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Notifications;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>
/// Runs on startup when the package is disabled (<c>HostedMcp:Enabled = false</c>)
/// and deletes every hosted MCP OpenIddict client this package could have
/// registered. Deleting an application through OpenIddict also removes its
/// tokens and authorizations, so existing MCP sessions end and no new tokens
/// can be issued for those clients.
/// </summary>
/// <remarks>
/// Without this, clients registered by an earlier (enabled) startup would stay
/// in the database: Umbraco's authorize endpoint accepts any registered client,
/// so MCP access would survive disabling the package.
/// </remarks>
public sealed class RemoveHostedMcpClientsHandler
    : INotificationAsyncHandler<UmbracoApplicationStartingNotification>
{
    private readonly IOpenIddictApplicationManager _applicationManager;
    private readonly HostedMcpOptions _options;
    private readonly ILogger<RemoveHostedMcpClientsHandler> _logger;

    public RemoveHostedMcpClientsHandler(
        IOpenIddictApplicationManager applicationManager,
        IOptions<HostedMcpOptions> options,
        ILogger<RemoveHostedMcpClientsHandler> logger)
    {
        _applicationManager = applicationManager;
        _options = options.Value;
        _logger = logger;
    }

    public async Task HandleAsync(
        UmbracoApplicationStartingNotification notification,
        CancellationToken cancellationToken)
    {
        // Before install/upgrade completes the OpenIddict tables may not exist
        // yet; there is nothing to clean up then anyway.
        if (notification.RuntimeLevel != RuntimeLevel.Run)
        {
            return;
        }

        int removed = await DeleteClientsAsync(
            _applicationManager, HostedMcpClientResolver.AllKnownClientIds(_options), "Disabled", _logger,
            cancellationToken);

        if (removed == 0)
        {
            _logger.LogInformation("[HostedMcp] Disabled: no MCP OAuth clients to remove.");
        }
    }

    /// <summary>
    /// Deletes each client id that exists (OpenIddict also removes its tokens and
    /// authorizations) and returns how many were removed.
    /// </summary>
    internal static async Task<int> DeleteClientsAsync(
        IOpenIddictApplicationManager applicationManager,
        IEnumerable<string> clientIds,
        string reason,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        int removed = 0;
        foreach (string clientId in clientIds)
        {
            object? application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
            if (application is null)
            {
                continue;
            }

            try
            {
                await applicationManager.DeleteAsync(application, cancellationToken);
            }
            catch (OpenIddictExceptions.ConcurrencyException)
            {
                // Another instance starting at the same time already removed it.
                logger.LogDebug("[HostedMcp] {Reason}: MCP OAuth client {ClientId} already removed.", reason, clientId);
                continue;
            }

            removed++;
            logger.LogInformation("[HostedMcp] {Reason}: removed MCP OAuth client {ClientId}.", reason, clientId);
        }

        return removed;
    }
}
