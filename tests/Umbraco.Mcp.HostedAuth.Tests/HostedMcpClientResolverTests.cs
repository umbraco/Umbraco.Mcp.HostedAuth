using System.Text;

namespace Umbraco.Mcp.HostedAuth.Tests;

/// <summary>
/// Snapshots of the clients the package registers. A change to a client id,
/// display name or origin shows up as a diff in a Snapshots/*.verified.txt file.
/// The Umbraco major in the URLs comes from the CMS version this branch builds against.
/// </summary>
public class HostedMcpClientResolverTests
{
    // Every catalog product forced on, so the result doesn't depend on which
    // product packages the test project happens to reference.
    private static HostedMcpOptions AllProductsEnabled()
    {
        var options = new HostedMcpOptions();
        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            options.Products[product.Key] = new ProductOverrideOptions { Enabled = true };
        }

        return options;
    }

    private static string Format(IEnumerable<ResolvedMcpClient> clients)
    {
        var text = new StringBuilder();
        foreach (ResolvedMcpClient client in clients)
        {
            text.AppendLine(client.ClientId);
            text.AppendLine($"  name: {client.DisplayName}");
            foreach (string origin in client.Origins)
            {
                text.AppendLine($"  - {origin}");
            }
        }

        return text.ToString();
    }

    [Fact]
    public void Cloud_AllProducts()
        => Snapshot.Match(Format(HostedMcpClientResolver.Resolve(AllProductsEnabled(), HostedMcpMode.Cloud)));

    [Fact]
    public void Cloud_Overrides()
    {
        HostedMcpOptions options = AllProductsEnabled();
        options.Products["cms"].Clients["developer"] = new ClientOverrideOptions { ClientId = "umbraco-cms-dev-mcp-hosted" };
        options.Products["forms"].Clients[ProductCatalog.SingleMcpVariant] = new ClientOverrideOptions
        {
            DisplayName = "Forms (custom)",
            Origins = ["https://forms.example.com"],
        };
        options.Products["engage"].Enabled = false;

        Snapshot.Match(Format(HostedMcpClientResolver.Resolve(options, HostedMcpMode.Cloud)));
    }

    [Fact]
    public void Cloud_AdditionalOrigins()
    {
        HostedMcpOptions options = AllProductsEnabled();
        // Appended to the convention list; a duplicate and a blank entry are dropped.
        options.Products["cms"].Clients["editor"] = new ClientOverrideOptions
        {
            AdditionalOrigins = ["https://smoke-editor.example.workers.dev", "https://cms.editor.19.mcp.umbraco.ai", " "],
        };
        // Appended to an explicit Origins list too.
        options.Products["forms"].Clients[ProductCatalog.SingleMcpVariant] = new ClientOverrideOptions
        {
            Origins = ["https://forms.example.com"],
            AdditionalOrigins = ["https://smoke-forms.example.workers.dev"],
        };

        Snapshot.Match(Format(HostedMcpClientResolver.Resolve(options, HostedMcpMode.Cloud)));
    }

    [Fact]
    public void SelfHosted_ReturnsConfiguredClients()
    {
        var options = new HostedMcpOptions
        {
            Clients =
            [
                new SelfHostedClientOptions { ClientId = "my-mcp", Origins = ["https://mcp.example.com"] },
                new SelfHostedClientOptions { ClientId = "named", DisplayName = "Named MCP", Origins = ["https://a.example.com", "https://b.example.com"] },
                // Skipped: no id, or no origins.
                new SelfHostedClientOptions { ClientId = "", Origins = ["https://ignored.example.com"] },
                new SelfHostedClientOptions { ClientId = "no-origins" },
            ],
        };

        Snapshot.Match(Format(HostedMcpClientResolver.Resolve(options, HostedMcpMode.SelfHosted)));
    }

    [Fact]
    public void AllKnownClientIds_IncludesOverridesRetiredAndSelfHosted()
    {
        HostedMcpOptions options = AllProductsEnabled();
        options.Products["cms"].Clients["developer"] = new ClientOverrideOptions { ClientId = "umbraco-cms-dev-mcp-hosted" };
        options.Clients = [new SelfHostedClientOptions { ClientId = "my-mcp", Origins = ["https://mcp.example.com"] }];

        Snapshot.Match(string.Join('\n', HostedMcpClientResolver.AllKnownClientIds(options).Order(StringComparer.Ordinal)));
    }

    private static IReadOnlyList<string> RemovalIds(HostedMcpOptions options)
        => HostedMcpClientResolver.CloudRemovalClientIds(
            options, HostedMcpClientResolver.Resolve(options, HostedMcpMode.Cloud));

    [Fact]
    public void Removal_DisabledProductClientIsDeleted()
    {
        HostedMcpOptions options = AllProductsEnabled();
        options.Products["engage"].Enabled = false;

        Assert.Contains("umbraco-engage-editor-mcp-hosted", RemovalIds(options));
        Assert.Contains("umbraco-engage-developer-mcp-hosted", RemovalIds(options));
        Assert.DoesNotContain("umbraco-forms-mcp-hosted", RemovalIds(options));
    }

    [Fact]
    public void Removal_CmsDisabled_CmsClientsDeleted()
    {
        var options = new HostedMcpOptions();
        foreach (ProductDefinition product in ProductCatalog.Products)
        {
            options.Products[product.Key] = new ProductOverrideOptions { Enabled = product.Key != "cms" };
        }

        IReadOnlyList<string> ids = RemovalIds(options);
        Assert.Contains("umbraco-cms-editor-mcp-hosted", ids);
        Assert.Contains("umbraco-cms-developer-mcp-hosted", ids);
    }

    [Fact]
    public void Removal_NeverIncludesSelfHostedClients()
    {
        HostedMcpOptions options = AllProductsEnabled();
        options.Products["engage"].Enabled = false;
        options.Clients = [new SelfHostedClientOptions { ClientId = "my-self-hosted", Origins = ["https://x.example.com"] }];

        Assert.DoesNotContain("my-self-hosted", RemovalIds(options));
    }

    [Fact]
    public void Removal_RetiredIdsAreIncluded()
    {
        IReadOnlyList<string> ids = RemovalIds(AllProductsEnabled());
        foreach (string retired in ProductCatalog.RetiredClientIds)
        {
            Assert.Contains(retired, ids);
        }
    }

    [Fact]
    public void Removal_NothingToDelete_WhenOnlyResolvedIdsKnown()
    {
        HostedMcpOptions options = AllProductsEnabled();
        IReadOnlyList<string> ids = RemovalIds(options);
        var resolved = HostedMcpClientResolver.Resolve(options, HostedMcpMode.Cloud).Select(c => c.ClientId);
        Assert.Empty(ids.Intersect(resolved));
        Assert.Empty(HostedMcpClientResolver.CloudRemovalClientIds(options, []).Except(HostedMcpClientResolver.AllKnownClientIds(options)));
    }
}
