using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Launcher.Core;

public sealed record NewsArticle(string Title, DateOnly Published, Uri Url, Uri? ImageUrl = null, byte[]? Image = null);
public sealed record NewsFeed(DateTimeOffset UpdatedAt, IReadOnlyList<NewsArticle> Articles);

public sealed partial class RockstarNews(Store store)
{
    public static Uri Newswire { get; } = new("https://www.rockstargames.com/newswire?tag=vi");
    private static readonly Uri GamePage = new("https://www.rockstargames.com/VI");
    private const int MaximumImageSize = 5_000_000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaximumImageSize };
    private static readonly HttpClient Images = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = MaximumImageSize
    };
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private string CacheFile => Path.Combine(store.LocalRoot, "rockstar-news.json");

    public NewsFeed? ReadCache()
    {
        try
        {
            Store.RejectLinks(CacheFile);
            using var stream = File.OpenRead(CacheFile);
            if (stream.Length > 21_000_000)
                return null;
            var feed = JsonSerializer.Deserialize<NewsFeed>(stream);
            return feed?.Articles is { Count: > 0 and <= 3 } articles &&
                articles.All(article => article is not null && !string.IsNullOrWhiteSpace(article.Title) && IsArticle(article.Url) &&
                    (article.ImageUrl is null || IsImageHost(article.ImageUrl)) &&
                    (article.Image is null || article.Image.Length <= MaximumImageSize))
                ? feed : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public async Task<NewsFeed> RefreshAsync(CancellationToken cancellationToken)
    {
        var html = await Http.GetStringAsync(GamePage, cancellationToken);
        var articles = Parse(html);
        if (articles.Count == 0)
            throw new InvalidDataException("A Rockstar não retornou notícias reconhecíveis.");
        var previous = ReadCache();
        var illustrated = await Task.WhenAll(articles.Select(article => FetchArticleImageAsync(article,
            previous?.Articles.FirstOrDefault(saved => saved.Url == article.Url), cancellationToken)));
        var feed = new NewsFeed(DateTimeOffset.UtcNow, illustrated);
        try { SaveCache(feed); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return feed;
    }

    private static async Task<NewsArticle> FetchArticleImageAsync(NewsArticle article, NewsArticle? cached,
        CancellationToken cancellationToken)
    {
        var fallback = article with { ImageUrl = cached?.ImageUrl, Image = cached?.Image };
        try
        {
            var html = await Http.GetStringAsync(article.Url, cancellationToken);
            var image = FindArticleImage(html, article.Url);
            if (image is null)
                return fallback;
            if (image == cached?.ImageUrl && cached.Image is { Length: > 0 })
                return fallback;

            using var response = await Images.GetAsync(image, cancellationToken);
            if (!response.IsSuccessStatusCode ||
                response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png"))
                return fallback;
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return bytes.Length > 0 ? article with { ImageUrl = image, Image = bytes } : fallback;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            (ex is HttpRequestException or OperationCanceledException or IOException or RegexMatchTimeoutException))
        {
            return fallback;
        }
    }

    public static Uri? FindArticleImage(string html, Uri article)
    {
        Uri? twitterImage = null;
        foreach (Match tag in MetaTag().Matches(html))
        {
            var attributes = MetaAttribute().Matches(tag.Value);
            var property = attributes.FirstOrDefault(attribute =>
                attribute.Groups["name"].Value.Equals("property", StringComparison.OrdinalIgnoreCase) ||
                attribute.Groups["name"].Value.Equals("name", StringComparison.OrdinalIgnoreCase))?.Groups["value"].Value.ToLowerInvariant();
            if (property is not ("og:image" or "twitter:image"))
                continue;
            var content = attributes.FirstOrDefault(attribute => attribute.Groups["name"].Value.Equals("content",
                StringComparison.OrdinalIgnoreCase))?.Groups["value"].Value;
            if (!Uri.TryCreate(article, WebUtility.HtmlDecode(content), out var image) || !IsImageHost(image))
                continue;
            if (property == "og:image")
                return image;
            twitterImage ??= image;
        }
        return twitterImage;
    }

    private static bool IsImageHost(Uri uri) =>
        uri is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 } &&
        uri.Host is "www.rockstargames.com" or "rockstargames.com" or "media.rockstargames.com" or
            "media-rockstargames-com.akamaized.net";

    public static IReadOnlyList<NewsArticle> Parse(string html)
    {
        // The official GTA VI page renders its latest Newswire cards in HTML.
        var articles = new List<NewsArticle>();
        foreach (Match link in ArticleLink().Matches(html))
        {
            if (!Uri.TryCreate(GamePage, DecodeText(link.Groups["url"].Value), out var url) || !IsArticle(url))
                continue;
            var card = HeadlineAndDate().Match(link.Groups["body"].Value);
            if (!card.Success || !DateOnly.TryParseExact(DecodeText(card.Groups["date"].Value),
                ["MMMM d, yyyy", "MMM d, yyyy"], English, DateTimeStyles.None, out var date))
                continue;
            var title = DecodeText(card.Groups["title"].Value);
            if (title.Length is > 0 and <= 300)
                articles.Add(new(title, date, new Uri(url.GetLeftPart(UriPartial.Path))));
        }
        return articles.DistinctBy(article => article.Url).OrderByDescending(article => article.Published).Take(3).ToArray();
    }

    private static bool IsArticle(Uri? url) =>
        url is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 } &&
        url.Host is "www.rockstargames.com" or "rockstargames.com" &&
        url.AbsolutePath.StartsWith("/newswire/article/", StringComparison.Ordinal) &&
        url.AbsolutePath.Length > "/newswire/article/".Length;

    private static string DecodeText(string html) => WebUtility.HtmlDecode(Tags().Replace(html, "")).Trim();

    private void SaveCache(NewsFeed feed)
    {
        var path = CacheFile;
        Store.RejectLinks(path);
        Directory.CreateDirectory(store.LocalRoot);
        var draft = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(draft, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(stream, feed);
            File.Move(draft, path, overwrite: true);
        }
        finally { File.Delete(draft); }
    }

    [GeneratedRegex("""<a\b[^>]*\bhref\s*=\s*["'](?<url>[^"']*/newswire/article/[^"']+)["'][^>]*>(?<body>.*?)</a\s*>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline, 2000)]
    private static partial Regex ArticleLink();

    [GeneratedRegex(@"<h[2-6]\b[^>]*>(?<title>.*?)</h[2-6]\s*>\s*<(?:p|time)\b[^>]*>(?<date>.*?)</(?:p|time)\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline, 500)]
    private static partial Regex HeadlineAndDate();

    [GeneratedRegex(@"<[^>]*>", RegexOptions.None, 500)]
    private static partial Regex Tags();

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase, 500)]
    private static partial Regex MetaTag();

    [GeneratedRegex("""(?<name>[\w:-]+)\s*=\s*(?<quote>["'])(?<value>.*?)\k<quote>""",
        RegexOptions.Singleline, 500)]
    private static partial Regex MetaAttribute();
}
