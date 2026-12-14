using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Launcher.Core;

public sealed record NewsArticle(string Title, DateOnly Published, Uri Url);
public sealed record NewsFeed(DateTimeOffset UpdatedAt, IReadOnlyList<NewsArticle> Articles);

public sealed partial class RockstarNews(Store store)
{
    public static Uri Newswire { get; } = new("https://www.rockstargames.com/newswire?tag=vi");
    private static readonly Uri GamePage = new("https://www.rockstargames.com/VI");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 5_000_000 };
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private string CacheFile => Path.Combine(store.LocalRoot, "rockstar-news.json");

    public NewsFeed? ReadCache()
    {
        try
        {
            Store.RejectLinks(CacheFile);
            using var stream = File.OpenRead(CacheFile);
            var feed = JsonSerializer.Deserialize<NewsFeed>(stream);
            return feed?.Articles is { Count: > 0 and <= 3 } articles &&
                articles.All(article => article is not null && !string.IsNullOrWhiteSpace(article.Title) && IsArticle(article.Url))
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
        var feed = new NewsFeed(DateTimeOffset.UtcNow, articles);
        try { SaveCache(feed); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return feed;
    }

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
}
