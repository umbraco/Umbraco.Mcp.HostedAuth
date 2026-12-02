using System.Text.Json;

namespace Umbraco.Mcp.HostedAuth.Tests;

public class HostedMcpProductsReportTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private static HostedMcpProductStatus Status(HostedMcpProductsResponse response, string key)
        => response.Products.Single(p => p.Key == key);

    [Fact]
    public void Cloud_ListsEveryCatalogProductInOrder()
        => Assert.Equal(
            ProductCatalog.Products.Select(p => p.Key),
            HostedMcpProductsReport.Build(new HostedMcpOptions(), HostedMcpMode.Cloud).Products.Select(p => p.Key));

    [Fact]
    public void Cms_IsAlwaysInstalled()
    {
        var options = new HostedMcpOptions();
        options.Products["cms"] = new ProductOverrideOptions { Enabled = false };

        HostedMcpProductStatus cms = Status(HostedMcpProductsReport.Build(options, HostedMcpMode.Cloud), "cms");

        Assert.True(cms.Installed);
        Assert.False(cms.Enabled);
    }

    [Fact]
    public void EnabledUnset_FollowsInstalled()
    {
        HostedMcpProductsResponse response = HostedMcpProductsReport.Build(new HostedMcpOptions(), HostedMcpMode.Cloud);

        Assert.All(response.Products, p => Assert.Equal(p.Installed, p.Enabled));
        Assert.True(Status(response, "cms").Enabled);            // installed
        Assert.False(Status(response, "automate").Installed);    // test project doesn't reference it
        Assert.False(Status(response, "automate").Enabled);
    }

    [Fact]
    public void EnabledTrue_WithoutPackage_IsEnabledButNotInstalled()
    {
        var options = new HostedMcpOptions();
        options.Products["automate"] = new ProductOverrideOptions { Enabled = true };

        HostedMcpProductStatus automate = Status(HostedMcpProductsReport.Build(options, HostedMcpMode.Cloud), "automate");

        Assert.False(automate.Installed);
        Assert.True(automate.Enabled);
    }

    [Fact]
    public void EnabledFalse_WithPackage_IsInstalledButNotEnabled()
    {
        var options = new HostedMcpOptions();
        options.Products["cms"] = new ProductOverrideOptions { Enabled = false };

        HostedMcpProductStatus cms = Status(HostedMcpProductsReport.Build(options, HostedMcpMode.Cloud), "cms");

        Assert.True(cms.Installed);
        Assert.False(cms.Enabled);
    }

    [Fact]
    public void SelfHosted_ReturnsNoProducts()
        => Assert.Empty(HostedMcpProductsReport.Build(new HostedMcpOptions(), HostedMcpMode.SelfHosted).Products);

    [Fact]
    public void MasterSwitchOff_ReportsEverythingDisabled()
    {
        var options = new HostedMcpOptions { Enabled = false };
        options.Products["automate"] = new ProductOverrideOptions { Enabled = true };

        HostedMcpProductsResponse response = HostedMcpProductsReport.Build(options, HostedMcpMode.Cloud);

        Assert.Equal(ProductCatalog.Products.Count, response.Products.Count);
        Assert.All(response.Products, p => Assert.False(p.Enabled));
        Assert.True(Status(response, "cms").Installed);
    }

    [Fact]
    public void Cloud_JsonBody()
        => Snapshot.Match(JsonSerializer.Serialize(
            HostedMcpProductsReport.Build(new HostedMcpOptions(), HostedMcpMode.Cloud), Json));
}
