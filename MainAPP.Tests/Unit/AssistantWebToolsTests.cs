using System.Net;
using System.Net.Http;
using System.Text;
using Kanban.Collector.Core.Models;
using MainAPP.Services;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public class AssistantWebToolsTests
{
    [Fact]
    public async Task Search_ReadsBingRss_AndKeepsFiveResults()
    {
        var handler = new StubHandler(_ => Xml(Rss(
            Enumerable.Range(1, 6)
                .Select(i => $"<item><title>结果{i}</title><link>https://example.com/{i}</link><description>摘要{i}</description></item>")
                .ToArray())));
        using var web = new AssistantWebTools(handler);

        var text = await web.SearchAsync("工业 看板 MES");

        Assert.Contains("搜索：工业 看板 MES", text);
        Assert.Contains("1. 结果1", text);
        Assert.Contains("https://example.com/1", text);
        Assert.Contains("摘要1", text);
        Assert.Contains("5. 结果5", text);
        Assert.DoesNotContain("结果6", text);
        Assert.Contains("format=rss", handler.LastRequest!.RequestUri!.Query);
        Assert.Contains("工业 看板 MES", Uri.UnescapeDataString(handler.LastRequest.RequestUri.Query));
    }

    [Fact]
    public async Task Search_EmptyQueryOrNoItems_ReturnsFriendlyText()
    {
        using var web = new AssistantWebTools(new StubHandler(_ => Xml(Rss())));

        Assert.Equal("请提供搜索关键词。", await web.SearchAsync("  "));
        Assert.Equal("没有搜到相关结果。", await web.SearchAsync("没有结果的关键词"));
    }

    [Fact]
    public async Task Fetch_StripsMarkupAndScripts_AndReturnsTitleAndBody()
    {
        const string html = """
            <html><head><title>看板 &amp; 质量</title>
            <style>p{color:red}</style><script>alert('x')</script></head>
            <body><h1>质量周报</h1><p>本周合格率 <b>98.5%</b>。</p><div>结论：<br/>保持。</div></body></html>
            """;
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html"),
        });
        using var web = new AssistantWebTools(handler, _ => [IPAddress.Parse("93.184.216.34")]);

        var text = await web.FetchAsync("https://example.com/report");

        Assert.Contains("标题：看板 & 质量", text);
        Assert.Contains("质量周报", text);
        Assert.Contains("本周合格率 98.5%", text);
        Assert.Contains("结论：", text);
        Assert.DoesNotContain("alert", text);
        Assert.DoesNotContain("color:red", text);
        Assert.DoesNotContain("<", text);
        Assert.Equal("https://example.com/report", handler.LastRequest!.RequestUri!.AbsoluteUri);
    }

    [Theory]
    [InlineData("http://127.0.0.1/admin")]
    [InlineData("http://localhost:8080/")]
    [InlineData("http://192.168.1.10/status")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[fe80::1]/")]
    [InlineData("http://[fd00::1]/")]
    public async Task Fetch_RefusesPrivateAndLoopbackAddresses(string url)
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("不应发出请求"));
        using var web = new AssistantWebTools(handler, _ => [IPAddress.Parse("93.184.216.34")]);

        Assert.Equal("只能访问公网地址。", await web.FetchAsync(url));
        Assert.Null(handler.LastRequest);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://example.com/a.txt")]
    [InlineData("not a url")]
    [InlineData("")]
    public async Task Fetch_RejectsNonHttpSchemes(string url)
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("不应发出请求"));
        using var web = new AssistantWebTools(handler, _ => [IPAddress.Parse("93.184.216.34")]);

        Assert.Equal("只支持 http 或 https 开头的完整网址。", await web.FetchAsync(url));
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Fetch_BlocksHostWhoseDnsResolvesToPrivateAddress()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("不应发出请求"));
        using var web = new AssistantWebTools(handler, _ => [IPAddress.Parse("172.16.0.8")]);

        Assert.Equal("只能访问公网地址。", await web.FetchAsync("https://intranet.example.com/"));
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public void PublicAddressCheck_CoversCommonRanges()
    {
        Assert.True(AssistantWebTools.IsPublicAddress(IPAddress.Parse("93.184.216.34")));
        Assert.True(AssistantWebTools.IsPublicAddress(IPAddress.Parse("223.5.5.5")));
        Assert.True(AssistantWebTools.IsPublicAddress(IPAddress.Parse("2400:3200::1")));
        Assert.False(AssistantWebTools.IsPublicAddress(IPAddress.Parse("0.0.0.0")));
        Assert.False(AssistantWebTools.IsPublicAddress(IPAddress.Parse("100.64.0.1")));
        Assert.False(AssistantWebTools.IsPublicAddress(IPAddress.Parse("172.31.255.255")));
        Assert.False(AssistantWebTools.IsPublicAddress(IPAddress.Parse("224.0.0.1")));
        Assert.False(AssistantWebTools.IsPublicAddress(IPAddress.Parse("::ffff:192.168.1.1")));
    }

    [Fact]
    public void Catalog_ExposesWebToolsForEveryRole_AndBrokerRoutesThem()
    {
        Assert.Contains(AssistantToolCatalog.All, tool => tool.Name == "web_search");
        Assert.Contains(AssistantToolCatalog.All, tool => tool.Name == "web_fetch");
        Assert.All(AssistantToolCatalog.All.Where(tool => tool.Name is "web_search" or "web_fetch"),
            tool => Assert.Null(AssistantToolCatalog.RequiredRole(tool.Name)));

        var web = new StubWebTools();
        var broker = new AssistantToolBroker(null!, null!, new RoleAuth(UserRole.Operator), web: web);

        Assert.Contains(broker.Tools, tool => tool.Name == "web_search");
        Assert.Contains(broker.Tools, tool => tool.Name == "web_fetch");
        Assert.Equal("search|今日铜价", broker.Execute("web_search", "{\"query\":\"今日铜价\"}", DateTime.Now, null, "铜价", CancellationToken.None));
        Assert.Equal("fetch|https://example.com/", broker.Execute("web_fetch", "{\"url\":\"https://example.com/\"}", DateTime.Now, null, "打开", CancellationToken.None));
        Assert.Equal("这次没有查到。", broker.Execute("web_search", "{}", DateTime.Now, null, "空", CancellationToken.None));
    }

    private static string Rss(params string[] items)
        => "<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\"><channel><title>必应</title>"
           + string.Concat(items)
           + "</channel></rss>";

    private static HttpResponseMessage Xml(string xml) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(xml, Encoding.UTF8, "application/xml"),
    };

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_respond(request));
        }
    }

    private sealed class StubWebTools : IAssistantWebTools
    {
        public Task<string> SearchAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult(query.Length == 0 ? "这次没有查到。" : $"search|{query}");

        public Task<string> FetchAsync(string url, CancellationToken cancellationToken = default)
            => Task.FromResult(url.Length == 0 ? "这次没有查到。" : $"fetch|{url}");
    }

    private sealed class RoleAuth : IAuthorizationService
    {
        public RoleAuth(UserRole role) => Role = role;

        public UserRole Role { get; }

        public bool IsInRole(UserRole required) => Role.AtLeast(required);

        public bool CanManageDevices => Role.IsEngineerOrAbove();

        public bool CanManageSystem => Role.IsAdmin();

        public event EventHandler? AuthorizationChanged
        {
            add { }
            remove { }
        }
    }
}
