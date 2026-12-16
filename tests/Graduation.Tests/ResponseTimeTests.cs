using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class ResponseTimeTests
{
    public static void CheckReport()
    {
        Require(!ValidPage("<h1>登录</h1>", 1000), "登录页不可算作目录成功。");
        var rows = string.Concat(Enumerable.Repeat("<td>fixture25-2520-2520-01</td><a>详情</a>", 20));
        Require(ValidPage("共 1000 条" + rows, 1000) && !ValidPage("共 1000 条" + rows, 100)
            && !ValidPage("共 100 条<a>详情</a>", 100), "筛选范围和每页条数必须匹配。");
        Require(ValidPage("共 100 条" + rows, 100, "fixture25-2520-2520-")
            && !ValidPage("共 100 条" + rows, 100, "fixture25-2520-2521-"),
            "同规模但学年错误的目录不可计为成功。");
        var samples = Enumerable.Range(1, 200).Reverse()
            .Select(i => new Sample(i, i == 2 ? 503 : i == 5 ? 500 : 200, i > 5)).ToArray();
        var result = Summarize(samples);
        Require(result.P95 == 190 && result.Errors == 5 && result.ServerErrors == 2 && result.Unavailable == 1,
            "第 190 项为 P95，业务异常、5xx、503 应分别统计。");
        Console.WriteLine("PASS #25 排序取第 190 项并区分业务异常、5xx 与 503");
    }

    public record Sample(double Ms, int Status, bool Valid, string Phase = "", int Round = 0,
        int Student = 0, string Action = "", DateTime StartUtc = default);
    public record Summary(double P95, int Errors, int ServerErrors, int Unavailable);

    public static Summary Summarize(Sample[] samples)
    {
        var ordered = samples.OrderBy(s => s.Ms).ToArray();
        return new(ordered[(int)Math.Ceiling(ordered.Length * .95) - 1].Ms,
            ordered.Count(s => !s.Valid), ordered.Count(s => s.Status is >= 500 and < 600),
            ordered.Count(s => s.Status == 503));
    }

    public static bool ValidPage(string html, int total, string prefix = "") =>
        html.Contains($"共 {total} 条") && Regex.Count(html, ">详情</a>") == 20
        && (prefix.Length == 0 || Regex.Count(html, "<td>" + Regex.Escape(prefix)) == 20);

    public static async Task RunAsync(string path, int firstYear, bool diagnose)
    {
        Require(typeof(ResponseTimeTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            == "Release", "请使用 Release 构建。");
        var (host, address, password) = await TopicHttpTests.StartAsync(path, diagnose ? $"Graduation.N01.{firstYear}" : null);
        await using var app = host;
        // StartAsync validates Graduation_Test and HTTPS before starting the host.
        using (var db = new SqlConnection(app.Configuration["ConnectionStrings:Graduation"]))
        {
            try { await db.OpenAsync(); }
            catch (SqlException e) { throw new InvalidOperationException($"测试库连接失败，SQL {e.Number}。"); }
            using var command = new SqlCommand("SELECT CONVERT(varchar(32),SERVERPROPERTY('ProductVersion'))", db);
            var version = (string)(await command.ExecuteScalarAsync())!;
            Require(version.StartsWith("16."), "要求 SQL Server 2022。");
            Console.WriteLine($"SQL Server {version}，.NET {Environment.Version}");
        }
        var prefix = $"fixture25-{firstYear}-";
        var clients = Enumerable.Range(1, 20).Select(_ => Create(address)).ToArray();
        var samples = new List<Sample>();
        var file = $"N01-{firstYear}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        using var output = new StreamWriter(File.Open(file, FileMode.CreateNew, FileAccess.Write));
        using var sql = diagnose ? new StreamWriter(File.Open(Path.ChangeExtension(file, "sql.csv"), FileMode.CreateNew, FileAccess.Write)) : null;
        using var trace = sql is null ? null : new ResponseTimeSqlTrace(sql);
        output.WriteLine("phase,rank,round,student,action,startUtc,ms,status,valid");
        try
        {
            for (int i = 0; i < clients.Length; i++)
            {
                using var login = await SignInAsync(clients[i], prefix + (i + 1), password);
                Require(login.StatusCode == HttpStatusCode.SeeOther && login.Headers.Location?.OriginalString == "/workspace",
                    $"样本 {i + 1} 登录失败，HTTP {(int)login.StatusCode}。");
            }

            // Only this cohort is included in the measured results. A year narrows 1000 rows to 100.
            var catalog = $"/topics?pageSize=20&q={prefix}";
            for (int round = 0; round < 22; round++)
            {
                var year = firstYear + round % 10;
                var requests = Enumerable.Range(0, 10).Select(i => new HttpRequestMessage(HttpMethod.Get,
                    (i + round) % 2 == 0 ? catalog : $"{catalog}&year={year}")).ToArray();
                samples.AddRange(await Wave(clients, requests, round < 2 ? "warmup" : "read", round < 2 ? round + 1 : round - 1, prefix, year));
            }
            var reads = Summarize(samples.Where(s => s.Phase == "read").ToArray());
            Console.WriteLine($"目录 {reads}");
            Require(samples.Any(s => s.Action == "first" && s.Valid), "未找到 1000 题样本，停止写入。");

            var tokens = new string[20];
            for (int round = 1; round <= 10; round++)
            {
                var title = $"{prefix}{firstYear + round - 1}-00";
                using var page = await clients[0].GetAsync("/topics?q=" + title);
                var html = await HtmlAsync(page);
                var link = Regex.Match(html, $"<td>{title}</td>.*?href=\"(/topics/[0-9]+)", RegexOptions.Singleline);
                Require(page.IsSuccessStatusCode && html.Contains("共 1 条") && link.Success, $"未找到唯一的 {title}。");
                var topic = link.Groups[1].Value;
                // Tokens belong to the authenticated student, not to a particular topic.
                for (int i = 0; i < (round == 1 ? clients.Length : 1); i++)
                {
                    using var detail = await clients[i].GetAsync(topic);
                    var body = await HtmlAsync(detail);
                    Require(detail.IsSuccessStatusCode && body.Contains("课题详情 / " + title)
                        && body.Contains("已报名 10 人 · 已通过 0 / 30 · 剩余 30 人") && body.Contains("id=\"apply\""),
                        $"{title} 不满足初态，禁止重复使用。");
                    tokens[i] = await TokenAsync(detail);
                }
                var posts = tokens.Select(token => new HttpRequestMessage(HttpMethod.Post, topic + "/applications")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["Statement"] = "申请参加本课题研究。",
                        ["__RequestVerificationToken"] = token
                    })
                }).ToArray();
                if (trace != null) trace.Round = round;
                samples.AddRange(await Wave(clients, posts, "write", round));
                if (trace != null) trace.Round = 0;
            }
            var writes = Summarize(samples.Where(s => s.Phase == "write").ToArray());
            Console.WriteLine($"报名 {writes}");
            Require(reads.P95 <= 2000 && writes.P95 <= 3000 && samples.All(s => s.Valid), "存在异常或超出 #25 阈值，请核对样本。");
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
            foreach (var group in samples.GroupBy(s => s.Phase))
            {
                int rank = 0;
                foreach (var s in group.OrderBy(s => s.Ms))
                    output.WriteLine(FormattableString.Invariant(
                        $"{s.Phase},{++rank},{s.Round},{s.Student},{s.Action},{s.StartUtc:O},{s.Ms:F4},{s.Status},{s.Valid}"));
            }
            Console.WriteLine($"样本 {file}，共 {samples.Count} 条。");
        }
    }

    static Task<Sample[]> Wave(HttpClient[] clients, HttpRequestMessage[] requests, string phase, int round,
        string prefix = "", int year = 0)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = requests.Select(async (request, i) =>
        {
            using var message = request;
            var action = request.Method == HttpMethod.Post ? "submit" :
                request.RequestUri!.OriginalString.Contains("&year=") ? "filter" : "first";
            await gate.Task;
            var utc = DateTime.UtcNow;
            var start = Stopwatch.GetTimestamp();
            try
            {
                using var response = await clients[i].SendAsync(message, HttpCompletionOption.ResponseContentRead);
                var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bool valid = action == "submit"
                    ? response.StatusCode == HttpStatusCode.SeeOther && response.Headers.Location?.OriginalString == "/me/applications"
                    : response.StatusCode == HttpStatusCode.OK && ValidPage(await HtmlAsync(response),
                        action == "first" ? 1000 : 100, action == "first" ? prefix : $"{prefix}{year}-");
                return new Sample(ms, (int)response.StatusCode, valid, phase, round, i + 1, action, utc);
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
            {
                return new Sample(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 0, false, phase, round, i + 1, action, utc);
            }
        }).ToArray();
        gate.SetResult();
        return Task.WhenAll(tasks);
    }

    public static async Task CheckSqlTraceAsync()
    {
        using var output = new StringWriter();
        using (var trace = new ResponseTimeSqlTrace(output))
        {
            trace.Round = 6;
            using var db = new SqlConnection();
            using var command = new SqlCommand("dbo.SubmitApplication", db) { CommandType = System.Data.CommandType.StoredProcedure };
            command.Parameters.Add("@Statement", System.Data.SqlDbType.NVarChar).Value = "DO_NOT_RECORD";
            try { await command.ExecuteNonQueryAsync(); }
            catch (InvalidOperationException) { /* Intentionally closed, no network. */ }
        }
        var csv = output.ToString();
        Require(csv.Contains("6,submit,") && csv.Contains(",error,") && !csv.Contains("DO_NOT_RECORD"),
            "诊断应仅输出失败阶段及脱敏指标。");
        Console.WriteLine("PASS #25 SqlClient 离线错误采集和参数脱敏");
    }
}
