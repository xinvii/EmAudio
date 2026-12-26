using System;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

/// <summary>The program's page on GitHub, and the newest version released there.</summary>
static class Updates
{
    /// <summary>The GitHub repository as "owner/name".</summary>
    const string Repository = "xinvii/EmAudio";

    public static string Page => "https://github.com/" + Repository;
    public static string FeedbackPage => Page + "/issues";
    public static string DownloadPage => Page + "/releases/latest";

    public static Version Current
    {
        get
        {
            var version = typeof(Updates).Assembly.GetName().Version;
            return new Version(version.Major, version.Minor, version.Build);
        }
    }

    /// <summary>The newest released version, or null when nothing has been released.</summary>
    public static async Task<Version> FindNewestAsync()
    {
        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("EmAudio/" + Current); // GitHub refuses requests without one
            using (var response = await client.GetAsync("https://api.github.com/repos/" + Repository + "/releases/latest"))
            {
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                return ReadTag(await response.Content.ReadAsStringAsync())
                    ?? throw new FormatException("The release has no version number.");
            }
        }
    }

    /// <summary>Reads the version from a release's tag, such as "v0.9.0" or "0.9".</summary>
    internal static Version ReadTag(string json)
    {
        var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?(\\d+)\\.(\\d+)(?:\\.(\\d+))?\"");
        if (!tag.Success) return null;
        int Part(int i) => tag.Groups[i].Success ? int.Parse(tag.Groups[i].Value) : 0;
        return new Version(Part(1), Part(2), Part(3));
    }
}
