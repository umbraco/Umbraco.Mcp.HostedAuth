namespace Umbraco.Mcp.HostedAuth;

/// <summary>One product in the <see cref="HostedMcpProductsReport"/>.</summary>
/// <param name="Key">The catalog product key (<c>cms</c>, <c>forms</c>, …).</param>
/// <param name="Installed">
/// The product's package is present. This does <b>not</b> mean licensed: an
/// unlicensed product fails at its own API.
/// </param>
/// <param name="Enabled">
/// <c>HostedMcp:Products:{key}:Enabled</c> when set, otherwise <paramref name="Installed"/>
/// (the rule client registration uses). A forced-on product without its package
/// reports <c>installed: false, enabled: true</c>.
/// </param>
public sealed record HostedMcpProductStatus(string Key, bool Installed, bool Enabled);

/// <summary>The body of <c>GET /umbraco/management/api/v1/hosted-mcp/products</c>.</summary>
public sealed record HostedMcpProductsResponse(IReadOnlyList<HostedMcpProductStatus> Products);

/// <summary>Builds the products response from configuration; kept separate from the controller so it can be tested.</summary>
public static class HostedMcpProductsReport
{
    public static HostedMcpProductsResponse Build(
        HostedMcpOptions options, HostedMcpMode mode)
    {
        // Resolve ignores Products in self-hosted mode, so catalog flags there
        // would describe things registration never acted on.
        if (mode == HostedMcpMode.SelfHosted)
        {
            return new HostedMcpProductsResponse([]);
        }

        return new HostedMcpProductsResponse(ProductCatalog.Products
            .Select(product => new HostedMcpProductStatus(
                product.Key,
                InstalledProductDetector.IsInstalled(product),
                // Master switch off: nothing is offered, whatever the product overrides say.
                options.Enabled && ProductCatalog.IsEnabled(options, product)))
            .ToArray());
    }
}
