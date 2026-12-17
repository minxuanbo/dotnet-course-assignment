using System.Diagnostics;
using System.Text.Json;
using Graduation.Infrastructure.Authentication;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal sealed partial class TransactionRaceTests(SqlConnection left, SqlConnection right, StreamWriter log, bool followup)
{
    public static void CheckEvidence()
    {
        Require(!DualApproval(0, 0, 2, null, 1), "不能接受双通过。");
        Require(!DualApproval(0, 51601, 1, 99, 1), "不能接受错误触发编号。");
        Require(DualApproval(51601, 0, 1, 2, 2), "乙先成功也应成立。");
        Require(!Won([0, 0], 51507) && !Won([0, 51506], 51507) && Won([51507, 0], 51507),
            "抢位必须只有一人成功，另一人因满额失败。");
        Require(!WishLimit([0, 51506], 3, 1, 1) && !WishLimit([51506, 0], 2, 1, 0)
            && WishLimit([51506, 0], 2, 0, 1), "志愿上限必须对应成功方及本批次实际待审数。");
        Console.WriteLine("PASS X02/X03/X04 双审、抢位和志愿证据判定");
    }

    private static bool DualApproval(int a, int b, int history, long? trigger, long winner) =>
        Won([a, b], 51601) && history == 1 && trigger == winner;

    private static bool Won(int[] codes, int conflict) =>
        codes[0] == 0 && codes[1] == conflict || codes[1] == 0 && codes[0] == conflict;

    private static bool WishLimit(int[] codes, int pending, int f, int g) =>
        Won(codes, 51506) && pending == 2 && (codes[0] == 0 ? (f, g) == (1, 0) : (f, g) == (0, 1));

    private record Student(long Id, int Pending);
    private record Invite(long Id, string State, string RV);
    private record App(long Id, long StudentId, string State, string RV, long? ReviewedBy, DateTime? ApprovedAt,
        DateTime? ClosedAt, string? CloseReason, long? TriggerId, long? ExitedBy, DateTime? ExitedAt, int History)
    {
        public DateTime? ReviewedAt { get; init; }
        public string? ExitReason { get; init; }
    }
    private record Topic(long Id, string Label, int SchoolYear, int WishLimit, string State, int Quota, long LeadId,
        string RV, int Approved)
    {
        // SQL Server omits empty child collections in this FOR JSON projection.
        public string? Title { get; init; }
        public App[] Apps { get; init; } = [];
        public Invite[] Invites { get; init; } = [];
    }
    private record Snapshot(long Lead, long Joint, long Major, Student[] Students, Topic[] Topics, int Violations)
    {
        public Topic this[string label] => Topics.Single(t => t.Label == label);
    }

    private void Save(object row) => log.WriteLine(JsonSerializer.Serialize(row));

    private async Task<Snapshot> Read(int round)
    {
        using var command = new SqlCommand(followup ? "EXEC dbo.Race28Snapshot @round" : "EXEC dbo.Race23Snapshot @round", left);
        command.Parameters.AddWithValue("@round", round);
        var data = JsonSerializer.Deserialize<Snapshot>((string)(await command.ExecuteScalarAsync())!)!;
        Require(data.Violations == 0 && data.Topics.All(t => t.Approved == t.Apps.Count(a => a.State == "Approved")),
            $"第 {round} 轮主指导、名额、撤题或计数异常。");
        if (followup)
            Require(data.Topics.Length == (round == 0 ? 12 : 7)
                && data.Topics.All(t => t.SchoolYear is >= 8533 and <= 8535 && t.Title == $"R28-{round}-{t.Label}"),
                "续验只使用 8533–8535 的 R28- 夹具。");
        return data;
    }

    private static async Task<int> Call(SqlConnection db, FormattableString sql,
        SqlTransaction? transaction = null, CancellationToken ct = default)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        var names = sql.GetArguments().Select((value, i) => command.Parameters.AddWithValue($"@p{i}", value).ParameterName);
        command.CommandText = string.Format(sql.Format, names.ToArray<object>());
        try { await command.ExecuteNonQueryAsync(ct); return 0; }
        catch (SqlException ex) { return ex.Number; }
    }

    private async Task<int[]> Race(FormattableString a, FormattableString b)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int> Start(SqlConnection db, FormattableString sql)
        {
            await gate.Task;
            return await Call(db, sql);
        }
        var first = Start(left, a);
        var second = Start(right, b);
        gate.SetResult();
        return await Task.WhenAll(first, second);
    }

    // The previous fixture can return eight Windows-1252 characters. The new projection casts to binary first.
    private static byte[] VersionBytes(string rv) => rv.Length == 16 ? Convert.FromHexString(rv) :
        System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(rv);

    private static FormattableString Approve(Topic t, int index = 0, long? actor = null) =>
        $"EXEC dbo.ReviewApprove {actor ?? t.LeadId},1,{t.Id},{t.Apps[index].Id},{VersionBytes(t.Apps[index].RV)}";
    private static FormattableString Apply(Student s, Topic t) =>
        $"EXEC dbo.SubmitApplication {s.Id},1,{t.Id},N'竞态验收'";
    private static FormattableString Withdraw(App a) =>
        $"EXEC dbo.WithdrawApplication {a.StudentId},1,{a.Id},{VersionBytes(a.RV)}";
    private static FormattableString Exit(Topic t, long actor) =>
        $"EXEC dbo.RecordExit {actor},1,{t.Id},{t.Apps[0].Id},{VersionBytes(t.Apps[0].RV)},1,N'线下确认'";

    private static bool Linked(App winner, App closed) =>
        winner.State == "Approved" && winner.ApprovedAt != null && winner.StudentId == closed.StudentId
        && closed.State == "Invalidated" && closed.CloseReason == "已被其他课题录取"
        && closed.TriggerId == winner.Id && closed.ClosedAt == winner.ApprovedAt;

    private async Task Round(int n)
    {
        var start = await Read(n);
        var s = start.Students;
        Require(s.Length == 5 && start.Topics.Length == 7 && start.Topics.All(t => t.WishLimit == 2
            && t.SchoolYear == (followup ? 8533 : 2223) && t.Quota == 1 && t.Apps.All(a => a.State == "Pending"))
            && start["C"].Invites.Single().State == "Accepted" && s[3].Pending == 0 && s[4].Pending == 1,
            $"第 {n} 轮需要全新夹具。");
        Require(start["A"].Apps.Length == 1 && start["B"].Apps.Length == 1 && start["C"].Apps.Length == 2
            && start["E"].Apps.Length == 1 && start.Topics.Sum(t => t.Apps.Length) == 5, "初始报名数量错误。");
        var dual = await Race(Approve(start["A"]), Approve(start["B"]));
        var last = await Race(Approve(start["C"]), Approve(start["C"], 1, start.Joint));
        var duplicate = await Race(Apply(s[3], start["D"]), Apply(s[3], start["D"]));
        var wishes = await Race(Apply(s[4], start["F"]), Apply(s[4], start["G"]));
        var end = await Read(n);
        Save(new { round = n, dual, last, duplicate, wishes, end });

        var win = end[dual[0] == 0 ? "A" : "B"];
        var lose = end[dual[0] == 0 ? "B" : "A"];
        var accepted = win.Apps.Single();
        var closed = lose.Apps.Single();
        Require(DualApproval(dual[0], dual[1], accepted.History, closed.TriggerId, accepted.Id)
            && accepted.ReviewedBy == win.LeadId && Linked(accepted, closed), $"X02 第 {n} 轮双审异常。");

        var c = end["C"];
        int i = last[0] == 0 ? 0 : 1;
        Require(Won(last, 51507) && c.Approved == c.Quota && c.Apps[i].State == "Approved"
            && c.Apps[i].ReviewedBy == (i == 0 ? end.Lead : end.Joint)
            && c.Apps[1 - i] == start["C"].Apps[1 - i], $"X03 第 {n} 轮抢位异常。");
        Require(Won(duplicate, 51505) && end["D"].Apps is [{ State: "Pending" } d] && d.StudentId == s[3].Id
            && end.Students[3].Pending == 1, $"X04 第 {n} 轮重复报名异常。");
        Require(WishLimit(wishes, end.Students[4].Pending, end["F"].Apps.Length, end["G"].Apps.Length)
            && end["E"].Apps.Single() == start["E"].Apps.Single(), $"X04 第 {n} 轮越限异常。");

        if (n == 100)
        {
            var retry = wishes[0] == 0 ? "G" : "F";
            var withdraw = await Call(left, Withdraw(end["E"].Apps.Single()));
            var apply = await Call(left, Apply(s[4], end[retry]));
            var after = await Read(n);
            Save(new { test = "X04-reuse", withdraw, apply, after });
            Require(withdraw == 0 && apply == 0 && after["E"].Apps.Single().State == "Withdrawn"
                && after[retry].Apps.Single().State == "Pending" && after.Students[4].Pending == 2, "撤回后应可报另一题。");
        }
    }

    public static async Task RunAsync(string path, string suite, string output, bool followup)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "仅限独占 Graduation_Test。");
        if (suite == "joint")
        {
            using var report = new StreamWriter(File.Open(output, FileMode.CreateNew, FileAccess.Write)) { AutoFlush = true };
            await JointWorkflow(path, report);
            return;
        }
        using var a = new SqlConnection(config.ConnectionString);
        using var b = new SqlConnection(config.ConnectionString);
        await Task.WhenAll(a.OpenAsync(), b.OpenAsync());
        Require(a.ServerProcessId != b.ServerProcessId && a.Database == "Graduation_Test" && b.Database == a.Database,
            "需要两个独立测试会话。");
        using var writer = new StreamWriter(File.Open(output, FileMode.CreateNew, FileAccess.Write)) { AutoFlush = true };
        var tests = new TransactionRaceTests(a, b, writer, followup);
        tests.Save(new { suite, followup, utc = DateTime.UtcNow, spid = new[] { a.ServerProcessId, b.ServerProcessId }, a.ServerVersion });
        if (suite == "rounds")
        {
            for (int n = 1; n <= 100; n++)
            {
                await tests.Round(n);
                if (n % 10 == 0) Console.WriteLine($"PASS X02/X03/X04 × 4 {n}/100");
            }
        }
        else if (suite == "ordered")
        {
            await tests.OrderedChanges(Path.GetDirectoryName(Path.GetFullPath(output))!);
        }
        else
        {
            var start = await tests.Read(0);
            if (followup)
                Require(start["A"].Apps.Single().State == "Pending" && start["C"].Apps.Single().State == "Pending"
                    && start["F"].Apps.Single().State == "Approved" && start["L"].Apps.All(a => a.State == "Pending")
                    && start["J"].Invites.Length == 0 && start["K"].Invites.Length == 0, "边界续验需要新的 0 轮。");
            await tests.Faults(path, start);
            await tests.CrossYear(start);
            await tests.Invitations(start);
            if (!followup)
                await tests.Changes(start);
        }
        tests.Save(new { passed = suite, utc = DateTime.UtcNow });
    }

    private async Task Faults(string path, Snapshot before)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var app = host;
        using var lead = Create(address);
        using var joint = Create(address);
        async Task<string> Login(HttpClient client, int n)
        {
            using var login = await SignInAsync(client, $"{(followup ? "A28-race" : "fixture23")}-{n}", password);
            Require((int)login.StatusCode == 303, $"教师 {n} 登录失败。");
            using var page = await client.GetAsync("/workspace");
            return await TokenAsync(page);
        }
        var token = await Login(lead, 0);
        var other = await Login(joint, 1);
        if (followup)
        {
            using var student = Create(address);
            var studentToken = await Login(student, 5);
            await ExitAndJointBoundaries(before, lead, joint, student, token, other, studentToken);
        }
        async Task<int> Post(Topic topic, int i = 0)
        {
            var row = topic.Apps[i];
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Version"] = Convert.ToHexString(VersionBytes(row.RV)),
                ["Confirmed"] = "true",
                ["__RequestVerificationToken"] = i == 0 ? token : other
            });
            using var response = await (i == 0 ? lead : joint).PostAsync($"/topics/{topic.Id}/applications/{row.Id}/approve", form);
            if ((int)response.StatusCode == 503)
                Require((await HtmlAsync(response)).Contains("刷新名单"), "503 应提示刷新名单。");
            return (int)response.StatusCode;
        }

        var fault = await Call(left, Approve(before["A"]));
        var http = await Post(before["A"]);
        var after = await Read(0);
        Save(new { test = "X05-rollback", fault, http, before, after });
        Require(fault == 547 && http == 503 && new[] { "A", "B" }.All(k =>
            before[k].Apps.Single() == after[k].Apps.Single() && after[k].Approved == 0
            && after[k].Apps.Single() is { State: "Pending", ApprovedAt: null, ClosedAt: null, CloseReason: null, TriggerId: null }),
            "X05 约束冲突应完整回滚。");

        using (var tx = left.BeginTransaction())
        {
            using var hold = new SqlCommand("""
                DECLARE @code int;
                EXEC @code=sys.sp_getapplock @Resource='Graduation.Write.v1', @LockMode='Exclusive',
                    @LockOwner='Transaction', @DbPrincipal='public', @LockTimeout=0;
                SELECT @code;
                """, left, tx);
            Require((int)(await hold.ExecuteScalarAsync())! >= 0, "未能持有写锁。");
            var watch = Stopwatch.StartNew();
            var busy = await Post(before["C"]);
            watch.Stop();
            tx.Rollback();
            var released = await Read(0);
            Save(new { test = "X05-timeout", busy, watch.ElapsedMilliseconds, released });
            Require(busy == 503 && watch.ElapsedMilliseconds >= 3000 && new[] { "C", "D" }.All(k =>
                before[k].Apps.Single() == released[k].Apps.Single() && released[k].Approved == 0),
                "X05 超时应提示重试且无写入。");
            Console.WriteLine($"PASS X05 SQL 547，HTTPS 503/503，锁等待请求 {watch.ElapsedMilliseconds} ms，版本不变");
        }
        var codes = await Task.WhenAll(Post(before["L"]), Post(before["L"], 1));
        var final = await Read(0);
        Save(new { test = "X03-https", codes, final });
        Require(codes.Order().SequenceEqual([303, 409]) && final["L"].Approved == 1
            && final["L"].Apps[Array.IndexOf(codes, 409)].State == "Pending", "X03 HTTPS 竞争结果异常。");
        Console.WriteLine("PASS X03 HTTPS 抢位 303/409");
    }

    private async Task CrossYear(Snapshot start)
    {
        var s = start.Students;
        var approve = await Call(left, Approve(start["C"]));
        var full = await Call(left, Apply(s[2], start["C"]));
        var admitted = await Read(0);
        var c = admitted["C"];
        var accepted = c.Apps.Single();
        Save(new { test = "X06-admission", approve, full, admitted });
        Require(approve == 0 && full == 51507 && c.Approved == 1 && c.SchoolYear < admitted["D"].SchoolYear
            && Linked(accepted, admitted["D"].Apps.Single()), "跨年失效或满额拒绝异常。");

        var exits = await Race(Exit(c, start.Lead), Exit(c, start.Joint));
        var reapplied = await Call(left, Apply(s[1], start["E"]));
        var released = await Read(0);
        var exited = released["C"].Apps.Single();
        using var result = new SqlCommand("EXEC dbo.MyResult @student,1", left);
        result.Parameters.AddWithValue("@student", s[1].Id);
        bool noTopic;
        using (var reader = await result.ExecuteReaderAsync())
            noTopic = await reader.ReadAsync() && reader.GetString(0) == "Exited" && reader.IsDBNull(1)
                && reader.IsDBNull(2) && reader.IsDBNull(3) && !await reader.ReadAsync();
        Save(new { test = "X06-exit", exits, reapplied, noTopic, released });
        Require(Won(exits, 51601) && exited.State == "Exited" && exited.ApprovedAt == accepted.ApprovedAt
            && exited.ExitedAt != null && exited.ExitedBy == (exits[0] == 0 ? start.Lead : start.Joint)
            && exited.History == 1 && released["D"].Apps.Single() is { State: "Pending", TriggerId: null, ClosedAt: null, CloseReason: null }
            && released["E"].Apps.Single().State == "Pending" && reapplied == 0 && noTopic, "退出恢复或跨年再报异常。");

        var reopen = await Call(left, Apply(s[2], c));
        var old = await Call(left, Exit(start["F"], start.Lead));
        var late = await Call(left, Apply(s[4], start["F"]));
        var end = await Read(0);
        Save(new { test = "X07", reopen, old, late, end });
        Require(released["C"].Approved == 0 && reopen == 0 && end["C"].Apps.Single(a => a.StudentId == s[2].Id).State == "Pending"
            && start["F"].Approved == 1 && old == 0 && late == 51503 && end["F"].Approved == 0
            && end["F"].Apps.Single().State == "Exited", "退出仅释放余量，不重开报名窗口。");
        if (followup)
        {
            var repeat = await Call(left, Exit(end["F"], start.Lead));
            var afterRepeat = await Read(0);
            Require(repeat == 51601 && afterRepeat["F"].Apps.Single() == end["F"].Apps.Single()
                && exited.ExitReason == "线下确认" && exited.ReviewedAt == accepted.ReviewedAt,
                "V17 已退出记录须拒绝重放并保留审核信息。");
            Save(new { test = "V17-repeat", repeat, before = end["F"], after = afterRepeat["F"] });
            Console.WriteLine("PASS V17 已退出记录以最新版本重复退出 51601，审核与退出字段保持");
        }
        Console.WriteLine("PASS X06/X07 跨年失效、重复退出、G1、恢复再报、满额与截止");
    }

    private static FormattableString Cancel(Topic t) =>
        $"EXEC dbo.ChangeTopic {t.LeadId},1,{t.Id},{VersionBytes(t.RV)},1,@Reason=N'撤题验收'";

    private async Task Changes(Snapshot start)
    {
        var g = start["G"];
        var h = start["H"];
        var i = start["I"];
        var student = await Race(Withdraw(g.Apps.Single()), Approve(g));
        var topic = await Race(Cancel(h), Approve(h));
        var quota = await Race(
            $"EXEC dbo.ChangeTopic {i.LeadId},1,{i.Id},{VersionBytes(i.RV)},0,N'R23-0-I',N'简介',N'要求',1,{JsonSerializer.Serialize(new[] { start.Major })}",
            Approve(i));
        var end = await Read(0);
        Save(new { test = "X11", student, topic, quota, end });
        Require(student switch
        {
            [0, 51601] => end["G"].Apps.Single().State == "Withdrawn",
            [51509, 0] => end["G"].Approved == 1,
            _ => false
        }, "撤回报名与通过结果矛盾。");
        Require(topic switch
        {
            [0, 51601] => end["H"].State == "Withdrawn" && end["H"].Apps.Single() is
            { State: "Invalidated", CloseReason: "课题已撤回", TriggerId: null },
            [51405, 0] => end["H"].State == "Published" && end["H"].Approved == 1,
            _ => false
        }, "撤题与通过结果矛盾。");
        Require(end["I"].Approved == 1 && (quota is [0, 0] && end["I"].Quota == 1
            || quota is [51405, 0] && end["I"].Quota == 2), "改额与通过结果矛盾。");
        Console.WriteLine("PASS X11 撤回报名、撤题、改额与通过");
    }

    private async Task Invitations(Snapshot start)
    {
        FormattableString Send(Topic t) => $"EXEC dbo.SendInvitation {start.Lead},1,{t.Id},{start.Joint}";
        FormattableString Reply(Invite v, bool yes) =>
            $"EXEC dbo.RespondInvite {start.Joint},1,{v.Id},{VersionBytes(v.RV)},{yes}";
        FormattableString Roster(Topic t) => $"EXEC dbo.ApplicationRoster {start.Joint},1,{t.Id}";
        var j = start["J"];
        var k = start["K"];
        var send = await Race(Send(j), Send(j));
        var other = await Call(left, Send(k));
        var waiting = await Read(0);
        var v = waiting["J"].Invites.Single();
        var denied = await Call(left, Roster(j));
        var reply = await Race(Reply(v, true), Reply(v, false));
        var access = await Call(left, Roster(j));
        var cancel = await Call(left, Cancel(k));
        var stale = await Call(left, Reply(waiting["K"].Invites.Single(), true));
        var end = await Read(0);
        Save(new { test = "X08", send, other, denied, reply, access, cancel, stale, waiting, end });
        Require(Won(send, 51702) && other == 0 && v.State == "Waiting" && denied == 51600
            && Won(reply, 51801) && end["J"].Invites.Single().State == (reply[0] == 0 ? "Accepted" : "Declined")
            && access == (reply[0] == 0 ? 0 : 51600) && cancel == 0 && stale == 51801
            && end["K"].Invites.Single().State == "Cancelled", "邀请、响应或撤题取消异常。");
        Console.WriteLine("PASS X08 重复邀请、接受与拒绝、权限、撤题后响应与主指导");
    }
}
