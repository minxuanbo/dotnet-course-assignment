using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Application.Batches;
using Graduation.Infrastructure.Applications;
using Graduation.Infrastructure.Authentication;
using Graduation.Infrastructure.Batches;
using Graduation.Infrastructure.Topics;
using Microsoft.Data.SqlClient;
using static AuthHttpClient;

internal static class PdfHttpTests
{
    private static readonly byte[] FirstPdf = "%PDF-1.4\nfirst acceptance\n%%EOF"u8.ToArray();
    private static readonly byte[] SecondPdf = "%PDF-1.7\nreplacement acceptance\n%%EOF"u8.ToArray();
    private static readonly byte[] ThirdPdf = "%PDF-1.7\nother topic acceptance\n%%EOF"u8.ToArray();
    private static readonly byte[] FourthPdf = "%PDF-2.0\nrejected replacement\n%%EOF"u8.ToArray();

    public static async Task RunSqlAsync(string path)
    {
        var config = GraduationSqlConnection.ForCourseDatabase(AuthSecrets.Read(path).ConnectionString);
        Require(config.InitialCatalog == "Graduation_Test", "附件验收仅允许使用 Graduation_Test。");
        var pdfRoot = Path.Combine(Path.GetTempPath(), "graduation-pdf-36", Guid.NewGuid().ToString("N"));
        var (host, address, password) = await TopicHttpTests.StartAsync(path, pdfDirectory: pdfRoot);
        await using var app = host;
        using var direct = new SqlConnection(config.ConnectionString);
        await direct.OpenAsync();
        await ExpectSqlAsync(direct, "EXEC dbo.ReadApplicationPdf -1, 0, -1", 51500);
        await ExpectSqlAsync(direct, "EXEC dbo.SubmitApplication -1, 0, -1, N'无效'", 51500);
        await ExpectSqlAsync(direct, "EXEC dbo.EditApplicationStatement -1, 0, -1, 0x0000000000000000, N'无效'", 51500);
        Console.WriteLine("PASS #36 附件过程拒绝无效会话，旧版提交参数仍可调用");

        var auth = new SqlAccountAuthStore(config.ConnectionString);
        async Task<SessionKey> Key(string name)
        {
            var login = await auth.FindLoginAsync(name, default);
            Require(login is not null, $"缺少测试身份 {name}。");
            return new(login!.Account.Id, login.SessionVersion);
        }
        async Task<HttpClient> Login(string name)
        {
            var client = Create(address);
            using var response = await SignInAsync(client, name, password);
            Require(response.StatusCode == HttpStatusCode.SeeOther, $"{name} 登录失败，实际 {(int)response.StatusCode}。");
            return client;
        }

        var adminKey = await Key("fixture12-admin");
        var ownerKey = await Key("fixture12-student");
        var leadKey = await Key("fixture14-0");
        var jointKey = await Key("fixture14-1");
        var otherTeacherKey = await Key("fixture14-2");
        var otherStudentKey = await Key("fixture14-3");
        var batches = new SqlBatchStore(config.ConnectionString);
        var topics = new SqlTopicStore(config.ConnectionString);
        var applications = new SqlApplicationStore(config.ConnectionString);
        var options = await topics.OptionsAsync(leadKey, default);
        var majorIds = options.Majors.Where(m => m.Name is "报名专业甲" or "名单验收专业")
            .Select(m => m.Id).ToArray();
        Require(majorIds.Length == 2, "缺少 #12/#14 测试专业。");
        var year = (short)Enumerable.Range(3550, 15).First(y => !options.Batches.Any(b => b.Year == y));
        var settings = new BatchSettings(year, new(2020, 1, 1), new(2099, 1, 1),
            new(2020, 1, 1), new(2099, 1, 1), 3, false);
        await batches.SaveAsync(adminKey, null, null, settings, default);
        var batch = (await batches.ReadAsync(adminKey, null, year, 0, 1, default)).Batches.Single();
        await batches.SetRegistrationAsync(adminKey, batch.Id, batch.Version, true, default);
        var marker = "pdf36-" + Guid.NewGuid().ToString("N");
        var titleA = marker + "-甲题";
        var titleB = marker + "-乙题";
        var topicA = await topics.PublishAsync(leadKey, batch.Id,
            new(titleA, "附件简介甲", "附件要求甲", 2, majorIds), default);
        var topicB = await topics.PublishAsync(otherTeacherKey, batch.Id,
            new(titleB, "附件简介乙", "附件要求乙", 2, majorIds), default);
        await topics.SendInvitationAsync(leadKey, topicA, jointKey.UserId, default);

        using var owner = await Login("fixture12-student");
        using var otherStudent = await Login("fixture14-3");
        using var lead = await Login("fixture14-0");
        using var joint = await Login("fixture14-1");
        using var otherTeacher = await Login("fixture14-2");
        using (var inbox = await joint.GetAsync("/me/invitations?q=" + marker))
        {
            var html = await HtmlAsync(inbox);
            var accept = Regex.Match(html, @"/me/invitations/(\d+)/accept").Value;
            var inviteVersion = Regex.Match(html, "name=\"Version\" value=\"([0-9A-F]{16})\"").Groups[1].Value;
            Require(accept.Length > 0 && inviteVersion.Length == 16, "联指未收到待响应邀请。");
            using var response = new FormUrlEncodedContent(new Dictionary<string, string> {
                ["Version"] = inviteVersion, ["__RequestVerificationToken"] = await TokenAsync(inbox) });
            using var accepted = await joint.PostAsync(accept, response);
            Require(accepted.StatusCode == HttpStatusCode.SeeOther, "联指接受邀请失败。");
        }

        using var detailA = await owner.GetAsync($"/topics/{topicA}");
        var detailHtml = await HtmlAsync(detailA);
        Require(detailHtml.Contains("enctype=\"multipart/form-data\"") && detailHtml.Contains("name=\"Pdf\"")
            && detailHtml.Contains("accept=\"application/pdf,.pdf\""), "报名页应提供单个 PDF 选择控件。");
        var ownerToken = await TokenAsync(detailA);
        using (var invalid = await PostMultipart(owner, $"/topics/{topicA}/applications", ownerToken,
            "无效附件", "not-pdf"u8.ToArray()))
        {
            Require(invalid.StatusCode == HttpStatusCode.BadRequest
                && (await HtmlAsync(invalid)).Contains("请重新选择一个不超过 5 MB 的 PDF 文件。"),
                "伪造 PDF 头必须在写入前返回 400。");
        }
        Require((await applications.MineAsync(ownerKey, new(year), default)).Total == 0 && FileCount(pdfRoot) == 0,
            "附件校验失败不得新增报名或文件。");
        Console.WriteLine("PASS 真实 TEST HTTPS 多部分表单拒绝非 PDF 文件头且不落库、不落盘");

        using (var submitted = await PostMultipart(owner, $"/topics/{topicA}/applications", ownerToken,
            "首次附件陈述", FirstPdf))
        {
            Require(submitted.StatusCode == HttpStatusCode.SeeOther
                && submitted.Headers.Location?.OriginalString == "/me/applications",
                $"带附件报名应 303 回到我的报名，实际 {(int)submitted.StatusCode}。");
        }
        var rowA1 = (await applications.MineAsync(ownerKey, new(year), default)).Rows.Single(r => r.Title == titleA);
        if (await applications.PdfKeyAsync(ownerKey, rowA1.Id, default) is not Guid firstKey)
            throw new InvalidOperationException("合法报名附件没有保存随机键。");
        var pathA1 = Path.Combine(pdfRoot, firstKey.ToString("N"));
        Require(rowA1 is { State: "Pending", HasPdf: true } && FileCount(pdfRoot) == 1
            && File.ReadAllBytes(pathA1).SequenceEqual(FirstPdf), "合法附件应写入随机命名文件并关联本人报名。");
        Console.WriteLine($"PASS 学年 {year} 带 PDF 报名 303，随机键落盘且首条报名编号 {rowA1.Id}");

        var listUrl = $"/me/applications?year={year}";
        using var minePage = await owner.GetAsync(listUrl);
        var mineHtml = await HtmlAsync(minePage);
        Require(mineHtml.Contains($"href=\"/applications/{rowA1.Id}/pdf\"")
            && mineHtml.Contains("enctype=\"multipart/form-data\"")
            && mineHtml.Contains("选择新文件将替换原附件。"), "本人报名页应显示下载和替换入口。");
        var ownerPageToken = await TokenAsync(minePage);
        var editUrl = $"/me/applications/{rowA1.Id}/statement?year={year}";
        using (var noFile = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["version"] = Convert.ToBase64String(rowA1.Version), ["Statement"] = "仅修改陈述",
            ["__RequestVerificationToken"] = ownerPageToken }))
        using (var edited = await owner.PostAsync(editUrl, noFile))
        {
            Require(edited.StatusCode == HttpStatusCode.SeeOther
                && edited.Headers.Location?.OriginalString == listUrl, "仅改陈述应保留筛选并 303。");
        }
        var rowA2 = (await applications.MineAsync(ownerKey, new(year), default)).Rows.Single(r => r.Title == titleA);
        Require(rowA2.Id == rowA1.Id && rowA2.SubmittedAt == rowA1.SubmittedAt
            && !rowA2.Version.SequenceEqual(rowA1.Version) && rowA2 is { Statement: "仅修改陈述", HasPdf: true }
            && await applications.PdfKeyAsync(ownerKey, rowA1.Id, default) == firstKey
            && File.ReadAllBytes(pathA1).SequenceEqual(FirstPdf), "仅改陈述必须保留编号、首次时间和原附件。");

        using var beforeReplace = await owner.GetAsync(listUrl);
        var replaceToken = await TokenAsync(beforeReplace);
        using (var replaced = await PostMultipart(owner, editUrl, replaceToken, "替换附件", SecondPdf,
            Convert.ToBase64String(rowA2.Version), "新附件.PDF"))
        {
            Require(replaced.StatusCode == HttpStatusCode.SeeOther
                && replaced.Headers.Location?.OriginalString == listUrl, "替换附件应 303 并保留筛选。");
        }
        var rowA3 = (await applications.MineAsync(ownerKey, new(year), default)).Rows.Single(r => r.Title == titleA);
        if (await applications.PdfKeyAsync(ownerKey, rowA1.Id, default) is not Guid secondKey)
            throw new InvalidOperationException("替换附件没有更新随机键。");
        var pathA2 = Path.Combine(pdfRoot, secondKey.ToString("N"));
        Require(rowA3.Id == rowA1.Id && rowA3.SubmittedAt == rowA1.SubmittedAt
            && rowA3 is { Statement: "替换附件", State: "Pending", HasPdf: true }
            && !rowA3.Version.SequenceEqual(rowA2.Version) && secondKey != firstKey
            && !File.Exists(pathA1) && FileCount(pdfRoot) == 1
            && File.ReadAllBytes(pathA2).SequenceEqual(SecondPdf),
            "替换必须保留报名编号和首次时间，并清理旧附件。");
        Console.WriteLine($"PASS 报名编号 {rowA1.Id} 不变，仅改陈述保留附件，替换更新随机键并删除旧文件");

        await DownloadAsync(owner, rowA1.Id, HttpStatusCode.OK, SecondPdf);
        await DownloadAsync(owner, rowA1.Id, HttpStatusCode.OK, SecondPdf);
        await DownloadAsync(lead, rowA1.Id, HttpStatusCode.OK, SecondPdf);
        await DownloadAsync(joint, rowA1.Id, HttpStatusCode.OK, SecondPdf);
        await DownloadAsync(otherStudent, rowA1.Id, HttpStatusCode.Forbidden);
        await DownloadAsync(otherTeacher, rowA1.Id, HttpStatusCode.Forbidden);
        Console.WriteLine("PASS 本人、主指导和已接受联指可下载，其他学生和跨题教师 403");

        using var detailB = await otherStudent.GetAsync($"/topics/{topicB}");
        var otherToken = await TokenAsync(detailB);
        using (var submittedB = await PostMultipart(otherStudent, $"/topics/{topicB}/applications", otherToken,
            "乙题附件陈述", ThirdPdf))
        {
            Require(submittedB.StatusCode == HttpStatusCode.SeeOther, "另一本题带附件报名应 303。");
        }
        var rowB = (await applications.MineAsync(otherStudentKey, new(year), default))
            .Rows.Single(r => r.Title == titleB);
        if (await applications.PdfKeyAsync(otherStudentKey, rowB.Id, default) is not Guid otherKey)
            throw new InvalidOperationException("乙题附件没有保存随机键。");
        var pathB = Path.Combine(pdfRoot, otherKey.ToString("N"));
        Require(rowB is { HasPdf: true, State: "Pending" } && FileCount(pdfRoot) == 2
            && File.ReadAllBytes(pathB).SequenceEqual(ThirdPdf), "两题附件应分别保存。");
        await DownloadAsync(otherStudent, rowB.Id, HttpStatusCode.OK, ThirdPdf);
        await DownloadAsync(otherTeacher, rowB.Id, HttpStatusCode.OK, ThirdPdf);
        await DownloadAsync(owner, rowB.Id, HttpStatusCode.Forbidden);
        await DownloadAsync(lead, rowB.Id, HttpStatusCode.Forbidden);
        await DownloadAsync(joint, rowB.Id, HttpStatusCode.Forbidden);

        using var workspace = await owner.GetAsync("/workspace");
        var noPdfToken = await TokenAsync(workspace);
        using (var noPdfForm = new FormUrlEncodedContent(new Dictionary<string, string> {
            ["Statement"] = "无附件陈述", ["__RequestVerificationToken"] = noPdfToken }))
        using (var noPdfSubmitted = await owner.PostAsync($"/topics/{topicB}/applications", noPdfForm))
        {
            Require(noPdfSubmitted.StatusCode == HttpStatusCode.SeeOther, "无附件仍应允许报名。");
        }
        var rowNoPdf = (await applications.MineAsync(ownerKey, new(year), default))
            .Rows.Single(r => r.Title == titleB);
        Require(!rowNoPdf.HasPdf && rowNoPdf.Id != rowB.Id && FileCount(pdfRoot) == 2,
            "无附件报名不得写入 PdfKey 或文件。");
        await DownloadAsync(owner, rowNoPdf.Id, HttpStatusCode.NotFound);
        await DownloadAsync(otherTeacher, rowNoPdf.Id, HttpStatusCode.NotFound);
        using var ownerFinalPage = await owner.GetAsync(listUrl);
        var ownerFinalHtml = await HtmlAsync(ownerFinalPage);
        Require(ownerFinalHtml.Contains($"href=\"/applications/{rowA1.Id}/pdf\"")
            && !ownerFinalHtml.Contains($"/applications/{rowNoPdf.Id}/pdf"), "列表仅在存在附件时显示下载入口。");
        Console.WriteLine($"PASS 无附件报名 {rowNoPdf.Id}，两端读取为 404 且无下载链接；跨生与跨题下载均 403");

        var currentOwnerToken = await TokenAsync(ownerFinalPage);
        using (var stale = await PostMultipart(owner, editUrl, currentOwnerToken, "旧版本替换", FourthPdf,
            Convert.ToBase64String(rowA1.Version)))
        {
            Require(stale.StatusCode == HttpStatusCode.Conflict
                && (await HtmlAsync(stale)).Contains("刷新我的报名"), "旧版本替换附件应 409。");
        }
        using var otherWorkspace = await otherStudent.GetAsync("/workspace");
        var otherEditToken = await TokenAsync(otherWorkspace);
        using (var forbidden = await PostMultipart(otherStudent, editUrl, otherEditToken, "越权替换", FourthPdf,
            Convert.ToBase64String(rowA3.Version)))
        {
            Require(forbidden.StatusCode == HttpStatusCode.Forbidden, "其他学生替换附件应 403。");
        }
        var retainedA = (await applications.MineAsync(ownerKey, new(year), default)).Rows.Single(r => r.Title == titleA);
        Require(retainedA.Id == rowA1.Id && retainedA.SubmittedAt == rowA1.SubmittedAt
            && retainedA.Version.SequenceEqual(rowA3.Version)
            && retainedA is { Statement: "替换附件", HasPdf: true }
            && await applications.PdfKeyAsync(ownerKey, rowA1.Id, default) == secondKey
            && FileCount(pdfRoot) == 2 && File.ReadAllBytes(pathA2).SequenceEqual(SecondPdf),
            "失败或越权编辑必须保留原附件并清理暂存文件。");
        await DownloadAsync(owner, rowA1.Id, HttpStatusCode.OK, SecondPdf);
        Console.WriteLine("PASS 旧版本 409、其他学生 403，原附件与报名编号保持且临时文件已回收");

        await batches.SetRegistrationAsync(adminKey, batch.Id,
            (await batches.ReadAsync(adminKey, null, year, 0, 1, default)).Batches.Single().Version, false, default);
        Console.WriteLine($"PASS #36 TEST 学年 {year}，标记 {marker}，附件目录 {pdfRoot}，批次已关闭");
    }

    private static async Task<HttpResponseMessage> PostMultipart(HttpClient client, string url, string token,
        string statement, byte[] pdf, string? version = null, string fileName = "个人材料.PDF")
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(statement), "Statement");
        if (version is not null) form.Add(new StringContent(version), "version");
        form.Add(new StringContent(token), "__RequestVerificationToken");
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "Pdf", fileName);
        return await client.PostAsync(url, form);
    }

    private static async Task DownloadAsync(HttpClient client, long id, HttpStatusCode expected, byte[]? expectedBytes = null)
    {
        using var response = await client.GetAsync($"/applications/{id}/pdf");
        Require(response.StatusCode == expected, $"下载报名 {id} 应为 {(int)expected}，实际 {(int)response.StatusCode}。");
        if (expectedBytes is null) return;
        var disposition = response.Content.Headers.ContentDisposition;
        var fileName = disposition?.FileName?.Trim('"');
        Require(response.Content.Headers.ContentType?.MediaType == "application/pdf"
            && disposition?.DispositionType == "attachment"
            && (fileName == $"application-{id}.pdf" || disposition.FileNameStar?.Trim('"') == $"application-{id}.pdf")
            && (await response.Content.ReadAsByteArrayAsync()).SequenceEqual(expectedBytes),
            $"授权下载 {id} 应返回完整 PDF 附件与响应头。");
    }

    private static async Task ExpectSqlAsync(SqlConnection connection, string sql, int expected)
    {
        try
        {
            using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException e)
        {
            Require(e.Number == expected, $"应拒绝为 SQL {expected}，实际 {e.Number}。");
            return;
        }
        throw new InvalidOperationException($"SQL 应拒绝为 {expected}。");
    }

    private static int FileCount(string directory) =>
        Directory.Exists(directory) ? Directory.GetFiles(directory).Length : 0;
}
