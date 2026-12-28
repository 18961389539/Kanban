using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MainAPP.Services;

/// <summary>AI 助手的联网能力：搜索公开资料与读取公网网页正文。</summary>
public interface IAssistantWebTools
{
    Task<string> SearchAsync(string query, CancellationToken cancellationToken = default);

    Task<string> FetchAsync(string url, CancellationToken cancellationToken = default);
}

/// <summary>
/// 联网工具实现：必应 RSS 搜索结果 + 网页正文提取。
/// 只允许访问公网 http/https 地址；回环、内网、链路本地等地址一律拒绝，避免被当成跳板访问本机或产线网络。
/// </summary>
public sealed class AssistantWebTools : IAssistantWebTools, IDisposable
{
    /// <summary>一次搜索最多带回的结果条数。</summary>
    public const int SearchResultCount = 5;

    /// <summary>一次网页读取最多带回的正文字符数。</summary>
    public const int MaxFetchChars = 4000;

    private const int MaxBodyBytes = 400_000;
    private const int MaxRedirects = 3;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _client;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly bool _ownsClient;

    /// <param name="handler">测试用的消息处理器；为空时走真实网络。</param>
    /// <param name="resolver">测试用的域名解析器；为空时走系统 DNS。</param>
    public AssistantWebTools(HttpMessageHandler? handler = null, Func<string, IPAddress[]>? resolver = null)
    {
        _ownsClient = handler == null;
        _client = handler == null
            ? new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All,
            })
            : new HttpClient(handler, disposeHandler: false);
        _client.Timeout = RequestTimeout;
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120 Safari/537.36");
        _client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(AcceptLanguageHeader());
        _resolve = resolver == null
            ? (host, ct) => Dns.GetHostAddressesAsync(host, ct)
            : (host, _) => Task.FromResult(resolver(host));
    }

    /// <summary>按当前界面语言构造 Accept-Language，优先返回用户语言并保留英文回退。</summary>
    private static string AcceptLanguageHeader()
    {
        var current = Localization.CurrentLanguageCode;
        var primary = current.Split('-')[0];
        return string.Equals(current, "zh-CN", StringComparison.OrdinalIgnoreCase)
            ? "zh-CN,zh;q=0.9,en;q=0.6"
            : $"{current},{primary};q=0.9,en;q=0.6";
    }

    public async Task<string> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        var keyword = (query ?? "").Trim();
        if (keyword.Length == 0)
            return "请提供搜索关键词。";
        var url = new Uri("https://cn.bing.com/search?format=rss&count=8&q=" + Uri.EscapeDataString(keyword));
        try
        {
            using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return $"搜索失败：HTTP {(int)response.StatusCode}。";
            var xml = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var items = ParseRss(xml).Take(SearchResultCount).ToList();
            if (items.Count == 0)
                return "没有搜到相关结果。";

            var builder = new StringBuilder();
            builder.Append("搜索：").Append(keyword);
            for (var i = 0; i < items.Count; i++)
            {
                builder.Append('\n').Append(i + 1).Append(". ").Append(items[i].Title);
                if (items[i].Link.Length > 0)
                    builder.Append("\n   ").Append(items[i].Link);
                if (items[i].Summary.Length > 0)
                    builder.Append("\n   ").Append(items[i].Summary);
            }

            return builder.ToString();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return "联网搜索失败，稍后再试。";
        }
    }

    public async Task<string> FetchAsync(string url, CancellationToken cancellationToken = default)
    {
        var raw = (url ?? "").Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return "只支持 http 或 https 开头的完整网址。";
        try
        {
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!await IsPublicHostAsync(uri, cancellationToken).ConfigureAwait(false))
                    return "只能访问公网地址。";
                using var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location != null)
                {
                    uri = new Uri(uri, response.Headers.Location);
                    if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                        return "只支持 http 或 https 网页。";
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                    return $"打开网页失败：HTTP {(int)response.StatusCode}。";
                var bytes = await ReadLimitedAsync(response, cancellationToken).ConfigureAwait(false);
                var html = Decode(bytes, response.Content.Headers.ContentType?.CharSet);
                var title = CleanText(Regex.Match(html, @"(?is)<title[^>]*>(.*?)</title>").Groups[1].Value);
                var body = HtmlToText(html);
                if (body.Length == 0)
                    body = "（网页没有可读取的正文。）";
                if (body.Length > MaxFetchChars)
                    body = body[..MaxFetchChars] + "\n（网页较长，只带了前面一段。）";
                var header = string.IsNullOrEmpty(title) ? $"网页：{uri}" : $"网页：{uri}\n标题：{title}";
                return header + "\n" + body;
            }

            return "网页重定向次数过多。";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return "打开网页失败，稍后再试。";
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
            _client.Dispose();
    }

    internal static IReadOnlyList<(string Title, string Link, string Summary)> ParseRss(string xml)
    {
        var items = new List<(string, string, string)>();
        if (string.IsNullOrWhiteSpace(xml))
            return items;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var document = XDocument.Load(reader);
            foreach (var item in document.Descendants("item"))
            {
                var title = CleanText(item.Element("title")?.Value ?? "");
                var link = (item.Element("link")?.Value ?? "").Trim();
                var summary = Shorten(CleanText(item.Element("description")?.Value ?? ""), 160);
                if (title.Length == 0 && link.Length == 0)
                    continue;
                items.Add((title, link, summary));
            }
        }
        catch (XmlException)
        {
            return items;
        }

        return items;
    }

    internal static string HtmlToText(string html)
    {
        if (string.IsNullOrEmpty(html))
            return "";
        var text = Regex.Replace(html, @"(?is)<(script|style|noscript|svg|template)[^>]*>.*?</\1>", " ");
        text = Regex.Replace(text, @"(?is)<br\s*/?>|</(p|div|li|tr|h[1-6]|section|article|header|footer|blockquote|pre|title)>", "\n");
        text = Regex.Replace(text, @"(?s)<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = text.Replace('\u00A0', ' ').Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n')
            .Select(line => Regex.Replace(line, @"[ \t\f\v]+", " ").Trim())
            .Where(line => line.Length > 0);
        return string.Join("\n", lines);
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            if (b[0] == 0 || b[0] == 10 || b[0] == 127)
                return false;
            if (b[0] == 169 && b[1] == 254)
                return false;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                return false;
            if (b[0] == 192 && b[1] == 168)
                return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                return false;
            return b[0] < 224;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC)
                return false;
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)
                return false;
            return b[0] != 0xFF;
        }

        return false;
    }

    private async Task<bool> IsPublicHostAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;
        var host = uri.Host.Trim('[', ']');
        if (host.Length == 0
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return false;

        IPAddress[] addresses;
        if (IPAddress.TryParse(host, out var literal))
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                addresses = await _resolve(host, cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                return false;
            }
        }

        return addresses.Length > 0 && addresses.All(IsPublicAddress);
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[16384];
        while (memory.Length < MaxBodyBytes)
        {
            var want = (int)Math.Min(buffer.Length, MaxBodyBytes - memory.Length);
            var read = await stream.ReadAsync(buffer.AsMemory(0, want), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
                break;
            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    private static string Decode(byte[] bytes, string? charset)
    {
        var name = NormalizeCharset(charset);
        if (name == null)
        {
            var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
            var match = Regex.Match(head, @"charset\s*=\s*[""']?\s*([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase);
            if (match.Success)
                name = NormalizeCharset(match.Groups[1].Value);
        }

        if (name != null)
        {
            try
            {
                EnsureCodePages();
                return Encoding.GetEncoding(name).GetString(bytes);
            }
            catch (Exception)
            {
            }
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static string? NormalizeCharset(string? charset)
    {
        var name = charset?.Trim().Trim('"', '\'').ToLowerInvariant();
        if (string.IsNullOrEmpty(name))
            return null;
        return name switch
        {
            "gb2312" or "gbk" or "gb_2312-80" => "gb18030",
            _ => name,
        };
    }

    private static int s_codePagesRegistered;

    private static void EnsureCodePages()
    {
        if (Interlocked.Exchange(ref s_codePagesRegistered, 1) != 0)
            return;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
        catch (Exception)
        {
        }
    }

    private static string CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var text = Regex.Replace(value, @"(?s)<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    private static string Shorten(string text, int max)
        => text.Length > max ? text[..max] + "…" : text;
}
