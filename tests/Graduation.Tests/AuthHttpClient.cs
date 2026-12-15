
using System.Net;
using System.Text.RegularExpressions;

internal static class AuthHttpClient
{
    public static HttpClient Create(Uri address, bool useCookies = true) =>
        new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = useCookies })
        {
            BaseAddress = address
        };

    public static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string account, string password, string? returnUrl = null)
    {
        using var page = await client.GetAsync("/login");
        page.EnsureSuccessStatusCode();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Account"] = account,
            ["Password"] = password,
            ["__RequestVerificationToken"] = await TokenAsync(page),
            ["ReturnUrl"] = returnUrl ?? ""
        });
        return await client.PostAsync("/login", form);
    }

    public static async Task<string> TokenAsync(HttpResponseMessage response)
    {
        var token = Regex.Match(await HtmlAsync(response), "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Require(token.Success, "表单缺少防伪令牌。");
        return token.Groups[1].Value;
    }

    public static async Task<string> HtmlAsync(HttpResponseMessage response) =>
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    public static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
