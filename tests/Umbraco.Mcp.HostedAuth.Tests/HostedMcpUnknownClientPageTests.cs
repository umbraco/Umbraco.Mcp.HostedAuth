using System.Text;

namespace Umbraco.Mcp.HostedAuth.Tests;

/// <summary>Snapshots of the page shown for an unregistered hosted MCP client id.</summary>
public class HostedMcpUnknownClientPageTests
{
    private static string Run(string clientId, HostedMcpOptions? options = null, bool installed = false)
    {
        UnknownClientDecision decision = HostedMcpUnknownClientPage.Decide(
            clientId, options ?? new HostedMcpOptions(), _ => installed);
        return $"{decision.Outcome}\n{HostedMcpUnknownClientPage.Message(decision)}\n";
    }

    private static HostedMcpOptions Disabled(string key)
        => new() { Products = { [key] = new ProductOverrideOptions { Enabled = false } } };

    [Fact]
    public void NotInstalled_SingleMcp() => Snapshot.Match(Run("umbraco-automate-mcp-hosted"));

    [Fact]
    public void NotInstalled_VariantProduct() => Snapshot.Match(Run("umbraco-engage-developer-mcp-hosted"));

    [Fact]
    public void ProductDisabled() => Snapshot.Match(Run("umbraco-forms-mcp-hosted", Disabled("forms"), installed: true));

    [Fact]
    public void DisabledAndNotInstalled_DisabledWins() => Snapshot.Match(Run("umbraco-forms-mcp-hosted", Disabled("forms")));

    [Fact]
    public void CmsNotRegistered_Generic() => Snapshot.Match(Run("umbraco-cms-editor-mcp-hosted", installed: true));

    [Fact]
    public void UnknownHostedPattern_Generic() => Snapshot.Match(Run("umbraco-nothing-mcp-hosted"));

    [Fact]
    public void RetiredId_Generic() => Snapshot.Match(Run("umbraco-forms-developer-mcp-hosted"));

    [Fact]
    public void InstalledButNotRegistered_Generic() => Snapshot.Match(Run("umbraco-forms-mcp-hosted", installed: true));

    [Theory]
    [InlineData("umbraco-back-office")]
    [InlineData("some-other-client")]
    [InlineData("umbraco--mcp-hosted")]
    [InlineData("")]
    public void NonHostedPattern_PassesThrough(string clientId)
    {
        UnknownClientDecision decision = HostedMcpUnknownClientPage.Decide(clientId, new HostedMcpOptions(), _ => false);
        Assert.Equal(UnknownClientOutcome.PassThrough, decision.Outcome);
        Assert.Null(HostedMcpUnknownClientPage.RenderHtml(decision));
    }

    [Fact]
    public void OverlongHostedPattern_PassesThrough()
    {
        string clientId = "umbraco-" + new string('x', 200) + "-mcp-hosted";
        Assert.False(HostedMcpUnknownClientPage.IsHostedPattern(clientId));
        Assert.Equal(
            UnknownClientOutcome.PassThrough,
            HostedMcpUnknownClientPage.Decide(clientId, new HostedMcpOptions(), _ => false).Outcome);
    }

    [Fact]
    public void EveryConventionClientId_FitsTheLengthCap()
    {
        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            foreach (string variant in product.Variants)
            {
                string id = variant == ProductCatalog.SingleMcpVariant
                    ? $"umbraco-{product.Key}-mcp-hosted"
                    : $"umbraco-{product.Key}-{variant}-mcp-hosted";
                Assert.True(HostedMcpUnknownClientPage.IsHostedPattern(id), id);
            }
        }
    }

    [Fact]
    public void ConventionIds_RoundTripForEveryCatalogClient()
    {
        var text = new StringBuilder();
        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            foreach (string variant in product.Variants)
            {
                string id = HostedMcpClientResolver.Resolve(
                        new HostedMcpOptions { Products = { [product.Key] = new ProductOverrideOptions { Enabled = true } } },
                        HostedMcpMode.Cloud)
                    .Select(c => c.ClientId)
                    .Single(c => HostedMcpClientResolver.TryParseConventionClientId(c) == (product, variant));
                text.AppendLine($"{id} -> {product.Key}/{variant}");
            }
        }

        Snapshot.Match(text.ToString());
    }

    [Fact]
    public void Html_IsEncodedPage()
    {
        string html = HostedMcpUnknownClientPage.RenderHtml(
            HostedMcpUnknownClientPage.Decide("umbraco-automate-mcp-hosted", new HostedMcpOptions(), _ => false))!;
        Assert.Contains("<p>Umbraco Automate isn&#39;t installed on this site", html);
    }
}
