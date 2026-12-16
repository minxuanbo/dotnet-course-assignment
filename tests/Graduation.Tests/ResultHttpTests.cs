using System.Net;
using Graduation.Application.Applications;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using static AuthHttpClient;

internal static class ResultHttpTests
{
    public static async Task RunSqlAsync(string path)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        var connection = AuthSecrets.Read(path).ConnectionString;
        var account = (await new SqlAccountAuthStore(connection).FindLoginAsync("fixture21-5", default))!;
        try
        {
            await new SqlApplicationStore(connection).ResultAsync(new(account.Account.Id, account.SessionVersion + 1), default);
            throw new InvalidOperationException("失效会话不能读取归属。");
        }
        catch (RegistrationException e) when (e.Failure == ApplicationFailure.Forbidden) { }
        Console.WriteLine("PASS 080 拒绝错误会话版本");
    }

    public static async Task AnonymousRequiresLoginAsync(HttpClient client)
    {
        using var page = await client.GetAsync("/me/result");
        Require(page.StatusCode == HttpStatusCode.Redirect && page.Headers.Location?.AbsolutePath == "/login",
            $"匿名查看我的毕设应跳转到登录，实际 {(int)page.StatusCode}。");
        Console.WriteLine("PASS 匿名访问我的毕设需登录");
    }
}
