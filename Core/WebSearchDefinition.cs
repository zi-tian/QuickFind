using System.Text.Json.Serialization;

namespace QuickFind.Core;

/// <summary>一条可配置网页搜索：关键字 + URL 模板，模板里的 {query} 会被查询词替换。</summary>
public sealed class WebSearchDefinition
{
    public bool Enabled { get; set; } = true;
    public string Keyword { get; set; } = "";
    public string Title { get; set; } = "";
    public string UrlTemplate { get; set; } = "";

    [JsonIgnore]
    public string Summary => (Enabled ? "" : "已停用 · ") + Keyword + "  " + Title;

    public WebSearchDefinition Clone() => new()
    {
        Enabled = Enabled,
        Keyword = Keyword,
        Title = Title,
        UrlTemplate = UrlTemplate,
    };

    public void Normalize()
    {
        Keyword = (Keyword ?? "").Trim();
        Title = (Title ?? "").Trim();
        UrlTemplate = (UrlTemplate ?? "").Trim();
        if (Title.Length == 0 && Keyword.Length > 0) Title = Keyword;
    }

    public string BuildUrl(string term)
        => (UrlTemplate ?? "").Replace("{query}", Uri.EscapeDataString(term ?? ""),
            StringComparison.OrdinalIgnoreCase);

    public static bool IsValidKeyword(string? keyword, out string error)
        => CommandDefinition.IsValidKeyword(keyword, out error);

    public bool IsValid(out string error)
    {
        Normalize();
        if (!IsValidKeyword(Keyword, out error)) return false;
        if (Title.Length == 0)
        {
            error = "名称不能为空";
            return false;
        }
        if (UrlTemplate.Length == 0)
        {
            error = "网址模板不能为空";
            return false;
        }
        if (!UrlTemplate.Contains("{query}", StringComparison.OrdinalIgnoreCase))
        {
            error = "网址模板需要包含 {query} 占位符";
            return false;
        }
        var probe = BuildUrl("quickfind");
        if (!Uri.TryCreate(probe, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            error = "网址模板需要是 http / https 地址";
            return false;
        }
        error = "";
        return true;
    }

    public static List<WebSearchDefinition> CreateDefaults() => new()
    {
        new() { Keyword = "g", Title = "Bing", UrlTemplate = "https://www.bing.com/search?q={query}" },
        new() { Keyword = "bd", Title = "百度", UrlTemplate = "https://www.baidu.com/s?wd={query}" },
        new() { Keyword = "zh", Title = "知乎", UrlTemplate = "https://www.zhihu.com/search?type=content&q={query}" },
        new() { Keyword = "gh", Title = "GitHub", UrlTemplate = "https://github.com/search?q={query}&type=repositories" },
    };

    public override string ToString() => Summary;
}
