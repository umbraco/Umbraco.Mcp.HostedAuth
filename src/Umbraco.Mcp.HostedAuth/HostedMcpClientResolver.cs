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

            if (!ProductCatalog.IsEnabled(options, product))
            {
                continue;
            }

            foreach (string variant in product.Variants)
            {
                clients.Add(ResolveClient(
                    product, variant, major, productOverride?.Clients.GetValueOrDefault(variant)));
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

            foreach (string variant in product.Variants)
            {
                ids.Add(ConventionClientId(product, variant));

                ClientOverrideOptions? clientOverride = productOverride?.Clients.GetValueOrDefault(variant);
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

    /// <summary>
    /// Cloud mode: ids this package could have registered earlier that no longer
    /// resolve (product disabled or uninstalled, or a retired id). Never includes
    /// <see cref="HostedMcpOptions.Clients"/> ids, so self-hosted clients and
    /// clients created by other code are left alone.
    /// </summary>
    public static IReadOnlyList<string> CloudRemovalClientIds(
        HostedMcpOptions options, IEnumerable<ResolvedMcpClient> resolved)
    {
        var keep = new HashSet<string>(resolved.Select(client => client.ClientId), StringComparer.Ordinal);
        foreach (SelfHostedClientOptions client in options.Clients)
        {
            if (!string.IsNullOrWhiteSpace(client.ClientId))
            {
                keep.Add(client.ClientId);
            }
        }

        return AllKnownClientIds(options).Where(id => !keep.Contains(id)).OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Maps a convention client id (<c>umbraco-{product}[-{variant}]-mcp-hosted</c>)
    /// back to its catalog product and variant, or <c>null</c> when it isn't one.
    /// Built from <see cref="ConventionClientId"/>, so the two can't drift.
    /// </summary>
    public static (ProductDefinition Product, string Variant)? TryParseConventionClientId(string clientId)
    {
        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            foreach (string variant in product.Variants)
            {
                if (string.Equals(clientId, ConventionClientId(product, variant), StringComparison.Ordinal))
                {
                    return (product, variant);
                }
            }
        }

        return null;
    }

    /// <summary>A product's display name in text shown to people: its catalog key, capitalised (<c>forms</c> becomes <c>Forms</c>).</summary>
    public static string ProductDisplayName(ProductDefinition product) => Capitalize(product.Key);

    // [cms, editor], or just [forms] for a single-MCP product. Joined with '-'
    // for the client id, ' ' for the display name and '.' for the host.
    private static string[] NameParts(ProductDefinition product, string variant)
        => variant == ProductCatalog.SingleMcpVariant ? [product.Key] : [product.Key, variant];

    private static string ConventionClientId(ProductDefinition product, string variant)
        => $"umbraco-{string.Join('-', NameParts(product, variant))}-mcp-hosted";

    private static ResolvedMcpClient ResolveClient(
        ProductDefinition product, string variant, int major, ClientOverrideOptions? over)
    {
        string clientId = over?.ClientId
            ?? ConventionClientId(product, variant);

        string displayName = over?.DisplayName
            ?? $"Umbraco {string.Join(' ', NameParts(product, variant).Select(Capitalize))} MCP Worker";

        IReadOnlyList<string> origins = (over?.Origins ?? ConventionOrigins(product, variant, major))
            .Concat(over?.AdditionalOrigins ?? [])
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new ResolvedMcpClient(clientId, displayName, origins);
    }

    // cms.editor.18.[dev.]mcp.umbraco.ai, plus any router origins for this client.
    private static string[] ConventionOrigins(ProductDefinition product, string variant, int major)
        => EnvironmentLabels
            .Select(label => $"https://{string.Join('.', NameParts(product, variant))}.{major}.{label}{Zone}")
            .Concat(ProductCatalog.Routers
                .Where(router => router.ProductKey == product.Key && router.Variant == variant)
                .SelectMany(router => router.Origins))
            .ToArray();

    private static string Capitalize(string value)
        => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
