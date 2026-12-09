using System.Net;
using System.Text.RegularExpressions;

namespace UCEMS.Tests.Infrastructure;

/// <summary>
/// A cookie-keeping HTTP client that behaves like a browser: it reads the anti-forgery token
/// from rendered pages and posts forms with it.
/// </summary>
public partial class BrowserSession(HttpClient client)
{
    public HttpClient Client { get; } = client;

    /// <summary>
    /// Starts an anonymous session that does not follow redirects, so tests can assert on them.
    /// </summary>
    public static BrowserSession Start(UcemsAppFactory app) => new(app.CreateClient());

    /// <summary>
    /// Loads <paramref name="pageUrl"/> and returns the anti-forgery token from its first form.
    /// </summary>
    /// <exception cref="InvalidOperationException">if the page contains no anti-forgery token.</exception>
    public async Task<string> GetAntiForgeryTokenAsync(string pageUrl)
    {
        var html = await Client.GetStringAsync(pageUrl);
        var match = TokenRegex().Match(html);
        if (!match.Success)
            throw new InvalidOperationException($"No anti-forgery token found on {pageUrl}.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    /// <summary>
    /// Posts a form, adding the anti-forgery token taken from <paramref name="tokenPageUrl"/> unless it is <c>null</c>.
    /// </summary>
    public async Task<HttpResponseMessage> PostFormAsync(string url, IDictionary<string, string> fields, string? tokenPageUrl)
    {
        var form = new Dictionary<string, string>(fields);
        if (tokenPageUrl is not null)
            form["__RequestVerificationToken"] = await GetAntiForgeryTokenAsync(tokenPageUrl);
        return await Client.PostAsync(url, new FormUrlEncodedContent(form));
    }

    /// <summary>
    /// Submits the login form like a user would.
    /// </summary>
    public Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        PostFormAsync("/Account/Login", new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["RememberMe"] = "false"
        }, tokenPageUrl: "/Account/Login");

    /// <summary>
    /// Submits the dedicated Admin Login form.
    /// </summary>
    public Task<HttpResponseMessage> AdminLoginAsync(string email, string password) =>
        PostFormAsync("/Account/AdminLogin", new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["RememberMe"] = "false"
        }, tokenPageUrl: "/Account/AdminLogin");

    /// <summary>
    /// Logs in and fails the test if the app does not redirect to a dashboard.
    /// </summary>
    public static async Task<BrowserSession> LoginAsAsync(UcemsAppFactory app, string email, string password)
    {
        var session = Start(app);
        var response = await session.LoginAsync(email, password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Dashboard", response.Headers.Location!.OriginalString);
        return session;
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();
}
