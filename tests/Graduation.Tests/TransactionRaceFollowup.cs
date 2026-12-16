using System.Diagnostics;
using System.Text.Json;
using static AuthHttpClient;

internal sealed partial class TransactionRaceTests
{
    private async Task ExitAndJointBoundaries(Snapshot before, HttpClient lead, HttpClient joint, HttpClient student,
        string leadToken, string jointToken, string studentToken)
    {
        var approved = before["F"].Apps.Single();
        var pending = before["C"].Apps.Single();

        async Task<int> ExitStatus(HttpClient client, long topicId, App row, string? token, bool confirmed = true,
            string reason = "线下确认", string? version = null)
        {
            var values = new Dictionary<string, string>
            {
                ["Version"] = version ?? Convert.ToHexString(VersionBytes(row.RV)),
                ["Confirmed"] = confirmed.ToString(), ["Reason"] = reason
            };
            if (token != null)
                values.Add("__RequestVerificationToken", token);
            using var form = new FormUrlEncodedContent(values);
            using var response = await client.PostAsync($"/topics/{topicId}/applications/{row.Id}/exit", form);
            return (int)response.StatusCode;
        }

        using var mine = await student.GetAsync("/me/applications");
        var page = await HtmlAsync(mine);
        Require((int)mine.StatusCode == 200 && page.Contains("已通过") && !page.Contains("/exit"),
            "已通过学生应能看历史且无退出入口。");
        long closed = before["F"].Id, open = before["C"].Id;
        var exits = new
        {
            student = await ExitStatus(student, closed, approved, studentToken),
            outsider = await ExitStatus(joint, closed, approved, jointToken),
            wrongTopic = await ExitStatus(lead, open, approved, leadToken),
            blank = await ExitStatus(lead, closed, approved, leadToken, reason: "　 "),
            tooLong = await ExitStatus(lead, closed, approved, leadToken, reason: new string('退', 501)),
            unconfirmed = await ExitStatus(lead, closed, approved, leadToken, confirmed: false),
            noToken = await ExitStatus(lead, closed, approved, null),
            stale = await ExitStatus(lead, closed, approved, leadToken, version: "0000000000000000"),
            pending = await ExitStatus(lead, open, pending, leadToken)
        };
        var topic = $"/topics/{open}";
        using var allowed = await lead.GetAsync(topic + "/edit");
        using var denied = await joint.GetAsync(topic + "/edit");
        using var data = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = jointToken,
            ["Version"] = Convert.ToHexString(VersionBytes(before["C"].RV)),
            ["Title"] = "仅主指导可改", ["Summary"] = "简介", ["Requirements"] = "要求",
            ["Quota"] = "1", ["MajorIds"] = before.Major.ToString()
        });
        using var edit = await joint.PostAsync(topic + "/edit", data);
        using var candidates = await lead.GetAsync(topic + "/candidates?q=A28-race-512");
        var candidate = InvitationHttpTests.CandidateId(await HtmlAsync(candidates));
        using var invite = await InvitationHttpTests.SendAsync(joint, topic, candidate, jointToken);
        var jointChecks = new { leadEdit = (int)allowed.StatusCode, getEdit = (int)denied.StatusCode,
            postEdit = (int)edit.StatusCode, sendInvite = (int)invite.StatusCode };
        var after = await Read(0);
        Save(new { test = "V17-V20", exits, jointChecks, before = new[] { before["C"], before["F"] },
            after = new[] { after["C"], after["F"] } });
        Require(exits is { student: 403, outsider: 403, wrongTopic: 403, blank: 400, tooLong: 400,
            unconfirmed: 400, noToken: 400, stale: 409, pending: 409 }, $"V17 退出拒绝结果异常：{exits}");
        Require(jointChecks is { leadEdit: 200, getEdit: 403, postEdit: 403, sendInvite: 403 },
            $"V20 联指管理边界异常：{jointChecks}");
        Require(new[] { "C", "F" }.All(k => before[k].RV == after[k].RV &&
            before[k].Apps.SequenceEqual(after[k].Apps) && before[k].Invites.SequenceEqual(after[k].Invites)),
            "拒绝动作不得改动课题、报名和邀请。");
        Console.WriteLine("PASS V17 学生无入口，直调/非指导/错配 403，无效确认理由及令牌 400，旧版与待审 409，记录不变");
        Console.WriteLine("PASS V20 主指导可编辑，联指读取编辑/提交编辑/增派均 403，记录不变");
    }

    private static async Task JointWorkflow(string path, StreamWriter report)
    {
        var (host, address, password) = await TopicHttpTests.StartAsync(path);
        await using var site = host;
        using var joint = Create(address);
        using var lead = Create(address);
        using var peer = await SignInAsync(joint, "A28-race-1", password);
        using var owner = await SignInAsync(lead, "A28-race-0", password);
        Require((int)peer.StatusCode == 303 && (int)owner.StatusCode == 303, "V20 指导账号登录失败。");
        var topic = await RosterHttpTests.FindAsync(joint, "R28-V20");
        var roster = topic + "/applications";

        string Article(string page, int student) =>
            page.Split("<article").Single(part => part.Contains($"A28-race-{student} ·")).Split("</article>")[0];
        async Task<string> ReadRoster(HttpClient client) => await DiscoveryHttpTests.ReadAsync(client, roster);
        async Task Review(string page, int student, string operation, string reason = "")
        {
            var row = Article(page, student);
            var id = System.Text.RegularExpressions.Regex.Match(row, @"/applications/(\d+)/");
            Require(id.Success, $"V20 学生 {student} 缺少报名操作表单。");
            await TopicChangeHttpTests.Post(joint, $"{roster}/{id.Groups[1].Value}/{operation}", new()
            {
                ["Version"] = TopicChangeHttpTests.Version(row),
                ["Confirmed"] = "true", ["Reason"] = reason
            }, 303);
            report.WriteLine(JsonSerializer.Serialize(new { test = "V20", topic, student, operation, status = 303 }));
        }

        var before = await ReadRoster(joint);
        Require(before.Contains("共 2 条") && Article(before, 513).Contains(">待审核</span>")
            && Article(before, 514).Contains(">待审核</span>"), "V20 需要同题两条新的待审报名。");
        await Review(before, 513, "approve");
        var afterApprove = await ReadRoster(joint);
        Require(afterApprove.Contains("已通过 1 / 1") && Article(afterApprove, 513).Contains(">已通过</span>"),
            "V20 联指通过后应占用唯一名额。");
        await Review(afterApprove, 514, "reject", "研究方向待调整");
        await Review(await ReadRoster(joint), 513, "exit", "已完成线下退出沟通");
        foreach (var client in new[] { joint, lead })
        {
            var final = await ReadRoster(client);
            Require(final.Contains("已通过 0 / 1") && final.Contains("剩余 1 人")
                && Article(final, 513).Contains(">已退出</span>") && Article(final, 513).Contains("已完成线下退出沟通")
                && Article(final, 514).Contains(">不通过</span>") && Article(final, 514).Contains("研究方向待调整"),
                "V20 双方名册须保留办理结果并释放名额。");
        }
        report.WriteLine(JsonSerializer.Serialize(new { passed = "V20", utc = DateTime.UtcNow }));
        Console.WriteLine("PASS V20 同一联指在同题通过、拒绝及退出均 303，双端一致且余量恢复");
    }

    private record LockWait(int Holder, int Waiter, string WaitType, string WaitResource, DateTimeOffset ObservedUtc);

    private static void WriteSignal(string path, object data)
    {
        using var output = File.Open(path + ".tmp", FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(output, data);
        output.Close();
        File.Move(path + ".tmp", path);
    }

    private async Task<int[]> OrderedPair(string directory, string label, FormattableString first, FormattableString second)
    {
        var samplePath = Path.Combine(directory, label + ".wait.json");
        Require(!File.Exists(samplePath), $"X11 {label} 已有观察记录，须使用新输出目录。");
        using var transaction = left.BeginTransaction();
        var winner = await Call(left, first, transaction);
        Require(winner == 0, $"X11 {label} 首请求实际 SQL {winner}。");
        WriteSignal(Path.Combine(directory, label + ".arm"), new { label, utc = DateTime.UtcNow });
        using var cancellation = new CancellationTokenSource();
        var watch = Stopwatch.StartNew();
        var contender = Call(right, second, ct: cancellation.Token);
        LockWait? sample = null;
        try
        {
            while (watch.ElapsedMilliseconds < 2100 && !contender.IsCompleted)
            {
                if (File.Exists(samplePath))
                {
                    sample = JsonSerializer.Deserialize<LockWait>(await File.ReadAllTextAsync(samplePath),
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    break;
                }
                await Task.Delay(15);
            }
            Require(sample is { WaitType: "LCK_M_X" } && sample.Holder == left.ServerProcessId
                && sample.Waiter == right.ServerProcessId && sample.ObservedUtc != default
                && sample.WaitResource.StartsWith("APPLICATION", StringComparison.OrdinalIgnoreCase)
                && !contender.IsCompleted && watch.ElapsedMilliseconds < 2300,
                $"X11 {label} 未证实第二请求正在等待首事务的应用锁。");
            await transaction.CommitAsync();
        }
        catch
        {
            await cancellation.CancelAsync();
            try { await contender; }
            catch (OperationCanceledException) { }
            throw;
        }

        var loser = await contender;
        Save(new { test = "X11-lock", label, sample, codes = new[] { winner, loser }, elapsedMs = watch.ElapsedMilliseconds });
        return [winner, loser];
    }

    private async Task OrderedChanges(string directory)
    {
        var start = await Read(0);
        var g = start["G"];
        var h = start["H"];
        var i = start["I"];
        Require(g.Apps is [{ State: "Pending" }] && h.Apps is [{ State: "Pending" }]
            && i is { Quota: 1, Apps: [{ State: "Pending" }, { State: "Pending" }] }
            && new[] { g, h, i }.All(t => t.State == "Published" && t.Approved == 0),
            "X11 G/H/I 需要全新待审记录。");
        var ready = Path.Combine(directory, "x11.observer-ready");
        Require(!File.Exists(ready), "存在旧观察就绪标记。");
        WriteSignal(Path.Combine(directory, "x11.ready.json"),
            new { holder = left.ServerProcessId, waiter = right.ServerProcessId, utc = DateTime.UtcNow });
        Console.WriteLine("X11 等待独立观察连接就绪");
        var deadline = Stopwatch.StartNew();
        while (!File.Exists(ready) && deadline.Elapsed < TimeSpan.FromSeconds(50))
            await Task.Delay(50);
        Require(File.Exists(ready), "X11 观察连接未就绪，未开始事务。");

        var student = await OrderedPair(directory, "G", Approve(g), Withdraw(g.Apps.Single()));
        var afterG = await Read(0);
        Save(new { test = "X11-G", before = g, after = afterG["G"], student });
        Require(student is [0, 51509] && afterG["G"].Apps.Single() is { State: "Approved", History: 1 },
            "先通过时撤报名应失败，唯一录取须保留。");

        var topic = await OrderedPair(directory, "H", Approve(h), Cancel(h));
        var afterH = await Read(0);
        Save(new { test = "X11-H", before = h, after = afterH["H"], topic });
        Require(topic is [0, 51405] && afterH["H"] is { State: "Published", Approved: 1 },
            "先通过时撤题应失败，课题和录取须保留。");

        var majors = JsonSerializer.Serialize(new[] { start.Major });
        var quota = await OrderedPair(directory, "I",
            $"EXEC dbo.ChangeTopic {i.LeadId},1,{i.Id},{VersionBytes(i.RV)},0,{i.Title!},N'简介',N'要求',2,{majors}",
            Approve(i));
        var intermediate = await Read(0);
        Require(quota is [0, 0] && intermediate["I"] is { Quota: 2, Approved: 1 }
            && intermediate["I"].Apps[1] == i.Apps[1], "先改额后审核应保留未处理的第二份报名。");
        var second = await Call(left, Approve(intermediate["I"], 1));
        var end = await Read(0);
        Save(new { test = "X11-I", before = i, intermediate = intermediate["I"], after = end["I"], quota, second });
        Require(second == 0 && end["I"] is { Quota: 2, Approved: 2 } && end["I"].Apps.All(a => a.State == "Approved"),
            "新名额 2 应允许第二份也通过。");
        Console.WriteLine("PASS X11 三组真实应用锁等待：先通过再撤报名、先通过再撤题、先改额再审核到 2/2");
    }
}