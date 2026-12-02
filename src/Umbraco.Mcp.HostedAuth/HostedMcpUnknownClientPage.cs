using System.Net;

namespace Umbraco.Mcp.HostedAuth;

/// <summary>What to do with an authorize request for a client that isn't registered.</summary>
public enum UnknownClientOutcome
{
    /// <summary>Not a hosted-MCP client id: leave the request alone.</summary>
    PassThrough,

    /// <summary>A catalog product whose package isn't installed.</summary>
    NotInstalled,

    /// <summary>A catalog product switched off with <c>HostedMcp:Products:{key}:Enabled=false</c>.</summary>
    Disabled,

    /// <summary>Anything else that looks like a hosted-MCP client id.</summary>
    Generic,
}

/// <summary>The decision for an unregistered client id, plus the product it names (if any).</summary>
public sealed record UnknownClientDecision(UnknownClientOutcome Outcome, ProductDefinition? Product = null);

/// <summary>
/// Explains, on the authorize endpoint, why a hosted MCP worker's client isn't
/// registered on this site. The decision is a pure function of the client id,
/// the options and an installed-product check; no HTTP involved.
/// </summary>
public static class HostedMcpUnknownClientPage
{
    private const string Prefix = "umbraco-";
    private const string Suffix = "-mcp-hosted";

    // Longest convention id today is 37 characters (umbraco-commerce-developer-mcp-hosted).
    // The authorize endpoint is anonymous, so anything longer is never one of ours and is
    // left to OpenIddict instead of costing a client lookup.
    private const int MaxClientIdLength = 100;

    /// <summary>True when the id has the shape <c>umbraco-…-mcp-hosted</c> and a sane length.</summary>
    public static bool IsHostedPattern(string? clientId)
        => clientId is not null
           && clientId.Length > Prefix.Length + Suffix.Length
           && clientId.Length <= MaxClientIdLength
           && clientId.StartsWith(Prefix, StringComparison.Ordinal)
           && clientId.EndsWith(Suffix, StringComparison.Ordinal);

    /// <summary>
    /// Decides the outcome for a client id already known not to be registered.
    /// "Turned off" takes precedence over "not installed": it is the site's explicit choice.
    /// </summary>
    public static UnknownClientDecision Decide(
        string? clientId, HostedMcpOptions options, Func<ProductDefinition, bool> isInstalled)
    {
        if (!IsHostedPattern(clientId))
        {
            return new UnknownClientDecision(UnknownClientOutcome.PassThrough);
        }

        (ProductDefinition Product, string Variant)? parsed = HostedMcpClientResolver.TryParseConventionClientId(clientId!);
        if (parsed is null)
        {
            return new UnknownClientDecision(UnknownClientOutcome.Generic);
        }

        ProductDefinition product = parsed.Value.Product;

        if (options.Products.TryGetValue(product.Key, out ProductOverrideOptions? productOverride)
            && productOverride.Enabled == false)
        {
            return new UnknownClientDecision(UnknownClientOutcome.Disabled, product);
        }

        return isInstalled(product)
            ? new UnknownClientDecision(UnknownClientOutcome.Generic)
            : new UnknownClientDecision(UnknownClientOutcome.NotInstalled, product);
    }

    /// <summary>The sentence shown to the person for a decision, or <c>null</c> for pass-through.</summary>
    public static string? Message(UnknownClientDecision decision)
    {
        string? name = decision.Product is null ? null : HostedMcpClientResolver.ProductDisplayName(decision.Product);

        return decision.Outcome switch
        {
            UnknownClientOutcome.NotInstalled =>
                $"Umbraco {name} isn't installed on this site, so the {name} MCP server can't connect to it.",
            UnknownClientOutcome.Disabled =>
                $"MCP access for Umbraco {name} is turned off on this site.",
            UnknownClientOutcome.Generic =>
                "This site isn't set up for this MCP server. Umbraco.Mcp.HostedAuth may need upgrading.",
            _ => null,
        };
    }

    /// <summary>The HTML page for a decision, or <c>null</c> for pass-through. Only catalog-derived text goes in; it is encoded anyway.</summary>
    public static string? RenderHtml(UnknownClientDecision decision)
    {
        string? message = Message(decision);
        if (message is null)
        {
            return null;
        }

        string text = WebUtility.HtmlEncode(message);
        return "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            + "<title>MCP server can't connect</title>\n"
            + "<style>body{font-family:system-ui,sans-serif;max-width:36rem;margin:4rem auto;padding:0 1rem;line-height:1.5}</style>\n"
            + "</head>\n<body>\n<h1>This MCP server can't connect</h1>\n"
            + $"<p>{text}</p>\n</body>\n</html>\n";
    }
}
