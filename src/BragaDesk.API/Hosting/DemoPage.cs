using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BragaDesk.Domain.Common;

namespace BragaDesk.API.Hosting;

/// <summary>
/// What index.html says besides itself in the public demo: a title, a text and a picture for a shared link, and the mark that
/// tells the PWA it is the demo. In the HTML that is sent, because whoever makes the preview of a link runs no scripts.
/// </summary>
public static partial class DemoPage
{
    [GeneratedRegex("<title>.*?</title>")]
    private static partial Regex TitleTag();

    public const string Title = "BragaDesk: a simple customer manager for small businesses";
    public const string Description = "It shows who needs you today. Look around with invented customers, without signing up.";
    public const string Picture = "/demo/share.png";
    public const int PictureWidth = 1200;
    public const int PictureHeight = 627;
    private const string PictureText = "The Today page of BragaDesk with invented customers.";

    /// <summary>Everybody gets the same page, also for other addresses: the service worker keeps only one.</summary>
    public static string AddTo(string index, string origin)
    {
        var site = origin.TrimEnd('/');
        var numbers = JsonSerializer.Serialize(new { lookAroundHours = DemoLimits.LookAroundHours, accountDays = DemoLimits.AccountDays });
        (string Kind, string Name, string Value)[] tags =
        [
            ("name", "bd-demo", numbers),
            ("name", "description", Description),
            ("property", "og:type", "website"),
            ("property", "og:site_name", "BragaDesk"),
            ("property", "og:title", Title),
            ("property", "og:description", Description),
            ("property", "og:url", site + "/"),
            ("property", "og:image", site + Picture),
            ("property", "og:image:type", "image/png"),
            ("property", "og:image:width", $"{PictureWidth}"),
            ("property", "og:image:height", $"{PictureHeight}"),
            ("property", "og:image:alt", PictureText),
            ("name", "twitter:card", "summary_large_image"),
            ("name", "twitter:title", Title),
            ("name", "twitter:description", Description),
            ("name", "twitter:image", site + Picture),
        ];
        var head = string.Concat(tags.Select(t => $"  <meta {t.Kind}=\"{t.Name}\" content=\"{WebUtility.HtmlEncode(t.Value)}\">\n"))
            + $"  <link rel=\"canonical\" href=\"{WebUtility.HtmlEncode(site)}/\">\n";
        index = TitleTag().Replace(index, _ => $"<title>{WebUtility.HtmlEncode(Title)}</title>", 1); // what a search engine shows
        var end = index.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? index : index[..end] + head + index[end..];
    }

    /// <summary>The service worker refuses a page that has not the fingerprint in its list, so the list gets the one of our page.</summary>
    public static string CorrectList(string list, byte[] index)
    {
        var json = JsonNode.Parse(list)!.AsObject();
        if (json["hashTable"] is JsonObject table && table.ContainsKey("/index.html"))
        {
            table["/index.html"] = Convert.ToHexStringLower(SHA1.HashData(index)); // the kind the service worker uses
        }

        return json.ToJsonString();
    }
}
