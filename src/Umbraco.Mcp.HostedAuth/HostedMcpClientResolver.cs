using Umbraco.Cms.Core.Composing;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>A hosted MCP client with all convention-derived values resolved.</summary>
public sealed record ResolvedMcpClient(string ClientId, string DisplayName, IReadOnlyList<string> Origins);

/// <summary>
/// Produces the set of MCP clients to register. In <see cref="HostedMcpMode.Cloud"/>
/// mode, walks the <see cref="ProductCatalog"/>: a product is included when
/// installed (or forced on via config), and each of its variants becomes a
/// client whose id and origins follow the naming convention unless overridden.
/// In <see cref="HostedMcpMode.SelfHosted"/> mode, returns
/// <see cref="HostedMcpOptions.Clients"/> as-is.
/// </summary>
public static class HostedMcpClientResolver
{
    // The zone is fixed for all hosted MCP workers.
    private const string Zone = "mcp.umbraco.ai";

    // Environment labels woven into the worker origin: prod is transparent, dev
    // carries the ".dev" label (e.g. cms.editor.19.mcp.umbraco.ai and
    // cms.editor.19.dev.mcp.umbraco.ai). Both are always registered so either
    // worker can complete the flow.
    private static readonly string[] EnvironmentLabels = ["", "dev."];

    /// <summary>
    /// Override key (<c>HostedMcp:Products:{key}:Clients:default</c>) for the
    /// client of a product that has a single MCP and no variants.
    /// </summary>
    public const string SingleMcpOverrideKey = "default";

    /// <summary>The Umbraco major version, derived from the loaded core assembly.</summary>
    public static int MajorVersion
        => typeof(IComposer).Assembly.GetName().Version?.Major
           ?? throw new InvalidOperationException("Could not determine the Umbraco major version.");

    public static IReadOnlyList<ResolvedMcpClient> Resolve(HostedMcpOptions options, HostedMcpMode mode)
    {
        if (mode == HostedMcpMode.SelfHosted)
        {
            return options.Clients
                .Where(client => !string.IsNullOrWhiteSpace(client.ClientId) && client.Origins.Length > 0)
                .Select(client => new ResolvedMcpClient(
                    client.ClientId,
                    string.IsNullOrWhiteSpace(client.DisplayName) ? client.ClientId : client.DisplayName,
                    client.Origins))
                .ToArray();
        }

        int major = MajorVersion;
        var clients = new List<ResolvedMcpClient>();

        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            options.Products.TryGetValue(product.Key, out ProductOverrideOptions? productOverride);

            bool enabled = productOverride?.Enabled ?? InstalledProductDetector.IsInstalled(product);
            if (!enabled)
            {
                continue;
            }

            foreach (string? variant in VariantsOf(product))
            {
                ClientOverrideOptions? clientOverride = null;
                productOverride?.Clients.TryGetValue(variant ?? SingleMcpOverrideKey, out clientOverride);

                clients.Add(ResolveClient(product, variant, major, clientOverride));
            }
        }

        return clients;
    }

    /// <summary>
    /// Every client id this package could have registered, regardless of mode,
    /// installed-package detection or per-product on/off overrides: the
    /// convention id and any configured override for every catalog product and
    /// variant, the <see cref="ProductCatalog.RetiredClientIds"/>, plus the
    /// explicit self-hosted <see cref="HostedMcpOptions.Clients"/>.
    /// Used to clean up when the package is disabled.
    /// </summary>
    public static IReadOnlySet<string> AllKnownClientIds(HostedMcpOptions options)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            options.Products.TryGetValue(product.Key, out ProductOverrideOptions? productOverride);

            foreach (string? variant in VariantsOf(product))
            {
                ids.Add(ConventionClientId(product, variant));

                ClientOverrideOptions? clientOverride = null;
                productOverride?.Clients.TryGetValue(variant ?? SingleMcpOverrideKey, out clientOverride);
                if (!string.IsNullOrWhiteSpace(clientOverride?.ClientId))
                {
                    ids.Add(clientOverride.ClientId);
                }
            }
        }

        ids.UnionWith(ProductCatalog.RetiredClientIds);

        foreach (SelfHostedClientOptions client in options.Clients)
        {
            if (!string.IsNullOrWhiteSpace(client.ClientId))
            {
                ids.Add(client.ClientId);
            }
        }

        return ids;
    }

    // A product with no variants has one MCP, represented by a null variant.
    private static IEnumerable<string?> VariantsOf(ProductDefinition product)
        => product.Variants.Count == 0 ? [null] : product.Variants;

    // umbraco-cms-editor-mcp-hosted, or umbraco-forms-mcp-hosted with no variant.
    private static string ConventionClientId(ProductDefinition product, string? variant)
        => variant is null
            ? $"umbraco-{product.Key}-mcp-hosted"
            : $"umbraco-{product.Key}-{variant}-mcp-hosted";

    private static ResolvedMcpClient ResolveClient(
        ProductDefinition product, string? variant, int major, ClientOverrideOptions? over)
    {
        string clientId = over?.ClientId
            ?? ConventionClientId(product, variant);

        string displayName = over?.DisplayName
            ?? (variant is null
                ? $"Umbraco {Capitalize(product.Key)} MCP Worker"
                : $"Umbraco {Capitalize(product.Key)} {Capitalize(variant)} MCP Worker");

        IReadOnlyList<string> origins = over?.Origins
            ?? ConventionOrigins(product, variant, major);

        return new ResolvedMcpClient(clientId, displayName, origins);
    }

    // cms.editor.18.[dev.]mcp.umbraco.ai, or forms.18.[dev.]mcp.umbraco.ai with
    // no variant, plus any router origins for this client.
    private static string[] ConventionOrigins(ProductDefinition product, string? variant, int major)
        => EnvironmentLabels
            .Select(label => variant is null
                ? $"https://{product.Key}.{major}.{label}{Zone}"
                : $"https://{product.Key}.{variant}.{major}.{label}{Zone}")
            .Concat(ProductCatalog.Routers
                .Where(router => router.ProductKey == product.Key && router.Variant == variant)
                .SelectMany(router => router.Origins))
            .ToArray();

    private static string Capitalize(string value)
        => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
