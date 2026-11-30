using Microsoft.Extensions.DependencyModel;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>
/// A product that can expose hosted MCP workers.
/// </summary>
/// <param name="Key">
/// Stable product key, used as the client-id and host-name segment
/// (e.g. <c>cms</c> in <c>umbraco-cms-editor-mcp-hosted</c> /
/// <c>cms.editor.19.mcp.umbraco.ai</c>).
/// </param>
/// <param name="LibraryPrefix">
/// NuGet/runtime-library name prefix used to detect whether the product is
/// installed (e.g. <c>Umbraco.Commerce</c>). <c>null</c> means the product is
/// always considered installed (the CMS baseline).
/// </param>
/// <param name="Variants">The MCP worker variants this product exposes.</param>
/// <param name="RouterHosts">
/// Variants that are also served by a version-independent router worker, mapped
/// to the router's host label (e.g. <c>editor</c> → <c>editor.mcp.umbraco.ai</c>).
/// The router forwards login to this product's worker, so the router's origin is
/// registered on that variant's client alongside the major-versioned origins.
/// </param>
public sealed record ProductDefinition(
    string Key,
    string? LibraryPrefix,
    IReadOnlyList<string> Variants,
    IReadOnlyDictionary<string, string>? RouterHosts = null);

/// <summary>
/// The built-in catalog of Umbraco products that expose hosted MCP workers.
/// Detection is by installed NuGet package; registration for a detected product
/// can still be forced on/off or its clients overridden via configuration.
/// </summary>
public static class ProductCatalog
{
    // Start simple: every product exposes the same editor + developer variants.
    private static readonly string[] DefaultVariants = ["editor", "developer"];

    // Products whose standalone worker is a single developer MCP (no editor
    // MCP). Their tools also reach editors through the combined editor router,
    // which logs in with the CMS editor client, so no editor client is needed.
    private static readonly string[] DeveloperOnly = ["developer"];

    public static readonly IReadOnlyList<ProductDefinition> Products =
    [
        // always on; the editor variant also sits behind the editor router
        new ProductDefinition("cms", LibraryPrefix: null, DefaultVariants,
            RouterHosts: new Dictionary<string, string> { ["editor"] = "editor" }),
        new ProductDefinition("commerce", "Umbraco.Commerce", DefaultVariants),
        new ProductDefinition("engage", "Umbraco.Engage", DefaultVariants),
        new ProductDefinition("workflow", "Umbraco.Workflow", DefaultVariants),
        new ProductDefinition("forms", "Umbraco.Forms", DeveloperOnly),
        new ProductDefinition("automate", "Umbraco.Automate", DeveloperOnly),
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
