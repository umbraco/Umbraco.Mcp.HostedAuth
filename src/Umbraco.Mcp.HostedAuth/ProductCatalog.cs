using Microsoft.Extensions.DependencyModel;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>
/// A product that can expose hosted MCP workers.
/// </summary>
/// <param name="Key">
/// Stable product key, used as the client-id and host-name segment
/// (e.g. <c>cms</c> in <c>umbraco-cms-editor-mcp-hosted</c> /
/// <c>cms.editor.18.mcp.umbraco.ai</c>).
/// </param>
/// <param name="LibraryPrefix">
/// NuGet/runtime-library name prefix used to detect whether the product is
/// installed (e.g. <c>Umbraco.Commerce</c>). <c>null</c> means the product is
/// always considered installed (the CMS baseline).
/// </param>
/// <param name="Variants">
/// The MCP worker variants this product exposes. <see cref="ProductCatalog.SingleMcpVariant"/>
/// means one MCP with no variant in its names (<c>umbraco-forms-mcp-hosted</c> /
/// <c>forms.18.mcp.umbraco.ai</c>).
/// </param>
public sealed record ProductDefinition(
    string Key,
    string? LibraryPrefix,
    IReadOnlyList<string> Variants);

/// <summary>
/// A router worker that sits in front of several MCP workers and hands login to
/// one product's client. Its origins are added to that client's origins.
/// </summary>
/// <param name="ProductKey">The product whose client the router logs in with.</param>
/// <param name="Variant">The variant whose client the router logs in with.</param>
/// <param name="Origins">The router's fixed origins (prod and dev).</param>
public sealed record RouterDefinition(
    string ProductKey,
    string Variant,
    IReadOnlyList<string> Origins);

/// <summary>
/// The built-in catalog of Umbraco products that expose hosted MCP workers.
/// Detection is by installed NuGet package; registration for a detected product
/// can still be forced on/off or its clients overridden via configuration.
/// </summary>
public static class ProductCatalog
{
    /// <summary>
    /// Variant of a product with a single MCP. Left out of its client id and host,
    /// and used as its override key (<c>HostedMcp:Products:forms:Clients:default</c>).
    /// </summary>
    public const string SingleMcpVariant = "default";

    private static readonly string[] EditorAndDeveloper = ["editor", "developer"];
    private static readonly string[] SingleMcp = [SingleMcpVariant];

    public static readonly IReadOnlyList<ProductDefinition> Products =
    [
        new ProductDefinition("cms", LibraryPrefix: null, EditorAndDeveloper),        // always on
        new ProductDefinition("commerce", "Umbraco.Commerce", EditorAndDeveloper),
        new ProductDefinition("engage", "Umbraco.Engage", EditorAndDeveloper),
        new ProductDefinition("workflow", "Umbraco.Workflow", EditorAndDeveloper),
        new ProductDefinition("forms", "Umbraco.Forms", SingleMcp),
        new ProductDefinition("automate", "Umbraco.Automate", SingleMcp),
    ];

    /// <summary>
    /// Whether a product is switched on: the <c>HostedMcp:Products:{key}:Enabled</c>
    /// override when set (<c>false</c> = off even if installed, <c>true</c> = on even
    /// if not installed), otherwise whether the package is installed. Shared by
    /// client registration and the products endpoint so the two can't drift.
    /// </summary>
    public static bool IsEnabled(HostedMcpOptions options, ProductDefinition product)
        => options.Products.GetValueOrDefault(product.Key)?.Enabled
           ?? InstalledProductDetector.IsInstalled(product);

    /// <summary>Client ids an earlier release registered that the catalog no longer produces.</summary>
    public static readonly IReadOnlyList<string> RetiredClientIds =
    [
        // Forms and Automate before they became single-MCP products.
        "umbraco-forms-developer-mcp-hosted",
        "umbraco-automate-developer-mcp-hosted",
    ];

    /// <summary>
    /// Router workers. The editor router logs in through the CMS editor client,
    /// so its origins are added to that client.
    /// </summary>
    public static readonly IReadOnlyList<RouterDefinition> Routers =
    [
        new RouterDefinition("cms", "editor",
        [
            "https://editor.mcp.umbraco.ai",
            "https://editor.dev.mcp.umbraco.ai",
        ]),
    ];
}

/// <summary>
/// Detects whether a product's NuGet package is present in the running app by
/// inspecting the dependency context (the app's <c>.deps.json</c>), which lists
/// every referenced package regardless of assembly load state.
/// </summary>
public static class InstalledProductDetector
{
    public static bool IsInstalled(ProductDefinition product)
    {
        // No prefix => baseline product (CMS), always present.
        if (product.LibraryPrefix is null)
        {
            return true;
        }

        DependencyContext? context = DependencyContext.Default;
        if (context is null)
        {
            return false;
        }

        return context.RuntimeLibraries.Any(library =>
            library.Name.StartsWith(product.LibraryPrefix, StringComparison.OrdinalIgnoreCase));
    }
}
