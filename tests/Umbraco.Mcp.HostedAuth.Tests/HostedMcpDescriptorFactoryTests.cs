using System.Text;
using OpenIddict.Abstractions;

namespace Umbraco.Mcp.HostedAuth.Tests;

/// <summary>
/// Snapshots of the OpenIddict descriptors, mainly the redirect and logout URIs
/// each client is allowed to use.
/// </summary>
public class HostedMcpDescriptorFactoryTests
{
    private static string Format(OpenIddictApplicationDescriptor descriptor)
    {
        var text = new StringBuilder();
        text.AppendLine($"client: {descriptor.ClientId} ({descriptor.ClientType})");
        text.AppendLine($"name: {descriptor.DisplayName}");
        Section(text, "permissions", descriptor.Permissions.Order(StringComparer.Ordinal));
        Section(text, "settings", descriptor.Settings.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key} = {s.Value}"));
        Section(text, "redirect uris", descriptor.RedirectUris.Select(uri => uri.ToString()));
        Section(text, "post-logout redirect uris", descriptor.PostLogoutRedirectUris.Select(uri => uri.ToString()));
        return text.ToString();
    }

    private static void Section(StringBuilder text, string title, IEnumerable<string> lines)
    {
        text.AppendLine($"{title}:");
        foreach (string line in lines)
        {
            text.AppendLine($"  - {line}");
        }
    }

    private static ResolvedMcpClient CmsEditor()
        => HostedMcpClientResolver.Resolve(new HostedMcpOptions(), HostedMcpMode.Cloud)
            .Single(client => client.ClientId == "umbraco-cms-editor-mcp-hosted");

    [Fact]
    public void Cloud_CmsEditor_WithLiveAndDevAliases()
        => Snapshot.Match(Format(HostedMcpDescriptorFactory.Build(
            CmsEditor(), ["my-site", "dev-my-site"], new HostedMcpOptions())));

    [Fact]
    public void Cloud_CmsEditor_WithoutLocalhostCallback()
        => Snapshot.Match(Format(HostedMcpDescriptorFactory.Build(
            CmsEditor(), ["my-site"], new HostedMcpOptions { IncludeLocalhostCallback = false })));

    [Fact]
    public void SelfHosted_NoAliases()
    {
        var client = new ResolvedMcpClient("my-mcp", "My MCP", ["https://mcp.example.com"]);
        var options = new HostedMcpOptions
        {
            AccessTokenLifetime = TimeSpan.FromMinutes(30),
            RefreshTokenLifetime = TimeSpan.FromDays(1),
        };

        Snapshot.Match(Format(HostedMcpDescriptorFactory.Build(client, [], options)));
    }

    [Theory]
    [InlineData("http://127.0.0.1:8787", "http://127.0.0.1:8787|https://127.0.0.1:8787")]
    [InlineData("https://localhost:8787/", "http://localhost:8787|https://localhost:8787")]
    [InlineData("http://[::1]:8787", "http://[::1]:8787|https://[::1]:8787")]
    [InlineData("https://tunnel.example.com", "https://tunnel.example.com")]
    public void LocalhostCallbackOrigins(string configured, string expected)
        => Assert.Equal(
            expected.Split('|'),
            HostedMcpDescriptorFactory.LocalhostCallbackOrigins(configured));
}
