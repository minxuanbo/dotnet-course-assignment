using Graduation.Application.Applications;
using Graduation.Application.Authentication;
using Graduation.Web;
using Graduation.Web.Authentication;
using Graduation.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using static AuthHttpClient;

internal static class PdfTests
{
    private static readonly byte[] FirstPdf = "%PDF-1.4\nfirst\n%%EOF"u8.ToArray();
    private static readonly byte[] SecondPdf = "%PDF-1.7\nsecond\n%%EOF"u8.ToArray();
    private static readonly byte[] ThirdPdf = "%PDF-2.0\nthird\n%%EOF"u8.ToArray();

    private static FormFile FilePart(byte[] data, string name = "个人材料.PDF", string type = "application/pdf") =>
        new(new MemoryStream(data), 0, data.Length, "Pdf", name) { Headers = new HeaderDictionary(), ContentType = type };

    private static FormFile EmptyFilePart() =>
        new(Stream.Null, 0, 0, "Pdf", "") { Headers = new HeaderDictionary(), ContentType = "application/octet-stream" };

    public static async Task OfflineAsync()
    {
        await InvalidUploadsAsync();
        await StorageAsync();
        await ControllerAsync();
    }

    public static async Task InvalidUploadsAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var pdfs = new ApplicationPdfs(Path.Combine(root.FullName, "pdfs"));
            var store = new PdfStore();
            var large = new byte[5 * 1024 * 1024 + 1];
            FirstPdf.CopyTo(large, 0);
            foreach (var files in new FormFileCollection[] {
                new() { FilePart(FirstPdf, type: "text/plain") }, new() { FilePart(FirstPdf, "材料.pdf.exe") },
                new() { FilePart("other%PDF-"u8.ToArray()) }, new() { FilePart([]) },
                new() { FilePart(large) }, new() { FilePart(FirstPdf), FilePart(FirstPdf) } })
            {
                var http = new DefaultHttpContext { User = CookieSessionEvents.CreateTicket(new(1, 1)) };
                http.Request.ContentType = "multipart/form-data; boundary=test";
                http.Request.Form = new FormCollection(null, files);
                var controller = new ApplicationsController(store, pdfs)
                {
                    ControllerContext = new() { HttpContext = http }
                };
                var result = await controller.Submit(1, "陈述", default);
                Require(result is ViewResult && http.Response.StatusCode == 400 && store.SubmitCalls == 0,
                    $"无效附件应在写入前拒绝，实际 {http.Response.StatusCode}。");
            }
            Require(!Directory.Exists(pdfs.Directory), "无效附件不得创建存储目录或文件。");
            Console.WriteLine("PASS 附件 MIME、扩展、文件头、空文件、超限和多文件校验");
        }
        finally { root.Delete(true); }
    }

    public static async Task StorageAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var publicRoot = Directory.CreateDirectory(Path.Combine(root.FullName, "wwwroot")).FullName;
            foreach (var path in new[] { publicRoot, Path.Combine(publicRoot, "application-pdfs") })
            {
                try
                {
                    _ = new ApplicationPdfs(path, publicRoot);
                    throw new InvalidOperationException("静态目录内不得保存附件。");
                }
                catch (ArgumentException) { }
            }
            _ = new ApplicationPdfs(Path.Combine(root.FullName, "wwwroot-private"), publicRoot);

            var storage = new ApplicationPdfs(Path.Combine(root.FullName, "private-data"));
            var next = FilePart(SecondPdf);
            try
            {
                await storage.SaveAsync(next, _ => throw new RegistrationException(ApplicationFailure.Changed), default);
                throw new InvalidOperationException("必须传播版本冲突。");
            }
            catch (RegistrationException e) when (e.Failure == ApplicationFailure.Changed) { }
            Require(!Directory.Exists(storage.Directory) || !Directory.EnumerateFiles(storage.Directory).Any(),
                "首次提交失败也必须清理暂存文件。");

            var limit = new byte[5 * 1024 * 1024];
            "%PDF-1.7"u8.CopyTo(limit);
            var first = FilePart(limit, "../用户输入.PDF");
            Require(await ApplicationPdfs.IsValidAsync(first, default), "恰好 5 MB 应允许。");
            Guid current = default;
            await storage.SaveAsync(first, key =>
            {
                current = key;
                return Task.FromResult<Guid?>(null);
            }, default);
            var original = Directory.GetFiles(storage.Directory).Single();
            Require(current != Guid.Empty && Path.GetFileName(original) == current.ToString("N")
                && new FileInfo(original).Length == limit.Length, "存储名称由服务器随机生成，内容完整。");
            try
            {
                await storage.SaveAsync(next, _ => throw new RegistrationException(ApplicationFailure.Changed), default);
                throw new InvalidOperationException("必须传播版本冲突。");
            }
            catch (RegistrationException e) when (e.Failure == ApplicationFailure.Changed) { }
            Require(Directory.GetFiles(storage.Directory).Single() == original, "编辑失败只能保留原附件。");
            using var download = storage.Open(current);
            await storage.SaveAsync(next, _ => Task.FromResult<Guid?>(current), default);
            download.Dispose();
            var replacement = Directory.GetFiles(storage.Directory).Single();
            Require(!File.Exists(original) && new FileInfo(replacement).Length == next.Length
                && File.ReadAllBytes(replacement).SequenceEqual(SecondPdf),
                "替换应清除旧文件，即使旧文件正在下载。");
            Console.WriteLine("PASS 静态目录隔离、5 MB 边界、随机命名、失败回收、下载中替换清理");
        }
        finally { root.Delete(true); }
    }

    public static async Task ControllerAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var pdfs = new ApplicationPdfs(Path.Combine(root.FullName, "private-data"));
            var store = new PdfStore();
            var version = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

            var noFile = Controller(store, pdfs, [EmptyFilePart()]);
            var submitted = await noFile.Submit(1, "无附件陈述", default);
            Require(submitted is StatusCodeResult { StatusCode: 303 } && store.SubmitCalls == 1
                && store.SubmittedKey is null && noFile.Response.Headers.Location == "/me/applications",
                "浏览器空文件框应按无附件报名处理。");

            var initial = Controller(store, pdfs, [FilePart(FirstPdf)]);
            var firstSubmission = await initial.Submit(1, "首次提交", default);
            if (store.SubmittedKey is not Guid firstKey)
                throw new InvalidOperationException("有效附件提交必须生成随机存储键。");
            Require(firstSubmission is StatusCodeResult { StatusCode: 303 }
                && File.ReadAllBytes(PathFor(pdfs, firstKey)).SequenceEqual(FirstPdf),
                "有效附件应在数据库提交前完整写入随机文件。");

            store.SubmitFailure = new RegistrationException(ApplicationFailure.Duplicate);
            var failedSubmit = Controller(store, pdfs, [FilePart(SecondPdf)]);
            var duplicate = await failedSubmit.Submit(1, "重复报名", default);
            Require(duplicate is ViewResult && failedSubmit.Response.StatusCode == 409
                && store.SubmittedKey is Guid failedKey && !File.Exists(PathFor(pdfs, failedKey))
                && Directory.GetFiles(pdfs.Directory).Single() == PathFor(pdfs, firstKey),
                "报名失败应删除新文件并保留已有附件。");

            store.SubmitFailure = null;
            store.EditResult = firstKey;
            var replacement = Controller(store, pdfs, [FilePart(SecondPdf)]);
            var replaced = await replacement.EditStatement(77, version, "替换附件", default);
            if (store.EditedKey is not Guid secondKey)
                throw new InvalidOperationException("替换附件必须生成新的随机存储键。");
            Require(replaced is StatusCodeResult { StatusCode: 303 } && store.EditedId == 77
                && store.EditedVersion!.SequenceEqual(version) && secondKey != firstKey
                && File.ReadAllBytes(PathFor(pdfs, secondKey)).SequenceEqual(SecondPdf)
                && !File.Exists(PathFor(pdfs, firstKey)) && Directory.GetFiles(pdfs.Directory).Single() == PathFor(pdfs, secondKey),
                "替换保留报名编号并删除旧附件。");

            store.EditResult = secondKey;
            var retained = Controller(store, pdfs, [EmptyFilePart()]);
            Require(await retained.EditStatement(77, version, "仅改陈述", default) is StatusCodeResult { StatusCode: 303 }
                && store.EditedId == 77 && store.EditedKey is null
                && Directory.GetFiles(pdfs.Directory).Single() == PathFor(pdfs, secondKey),
                "未选新文件时修改陈述应保留原附件。");

            store.EditFailure = new RegistrationException(ApplicationFailure.Changed);
            var conflict = Controller(store, pdfs, [FilePart(ThirdPdf)]);
            var stale = await conflict.EditStatement(77, version, "旧页面", default);
            Require(stale is ViewResult view && conflict.Response.StatusCode == 409
                && view.ViewData["Conflict"] is string
                && store.EditedKey is Guid staleKey && !File.Exists(PathFor(pdfs, staleKey))
                && File.ReadAllBytes(PathFor(pdfs, secondKey)).SequenceEqual(SecondPdf)
                && Directory.GetFiles(pdfs.Directory).Single() == PathFor(pdfs, secondKey),
                "编辑冲突应保留原附件并清理暂存文件。");

            store.EditFailure = new RegistrationException(ApplicationFailure.Forbidden);
            var forbidden = Controller(store, pdfs, [FilePart(ThirdPdf)]);
            Require(await forbidden.EditStatement(77, version, "越权", default) is ForbidResult
                && store.EditedKey is Guid forbiddenKey && !File.Exists(PathFor(pdfs, forbiddenKey))
                && Directory.GetFiles(pdfs.Directory).Single() == PathFor(pdfs, secondKey),
                "越权编辑不得替换附件或留下暂存文件。");

            store.EditFailure = null;
            store.DownloadKey = secondKey;
            var reader = Controller(store, pdfs);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var action = await reader.Pdf(42, default);
                Require(action is FileStreamResult, "授权下载应返回附件流。");
                var download = (FileStreamResult)action;
                Require(download.ContentType == "application/pdf"
                    && download.FileDownloadName == "application-42.pdf", "授权下载应返回 PDF 附件流。");
                await using var stream = download.FileStream;
                using var content = new MemoryStream();
                await stream.CopyToAsync(content);
                Require(content.ToArray().SequenceEqual(SecondPdf), "下载内容应与已保存附件一致。");
            }
            Require(store.DownloadCalls == 2, "每次下载都必须重新执行服务端鉴权。");

            store.DownloadKey = null;
            Require(await reader.Pdf(42, default) is NotFoundResult, "无附件报名应返回 404。");
            store.DownloadFailure = new RegistrationException(ApplicationFailure.Forbidden);
            Require(await reader.Pdf(42, default) is ForbidResult, "无权读取附件应返回 403。");
            store.DownloadFailure = null;
            store.DownloadKey = Guid.NewGuid();
            Require(await reader.Pdf(42, default) is NotFoundResult, "附件文件缺失应返回 404。");
            Console.WriteLine("PASS 控制器允许无附件、替换编号不变、失败回收、逐次鉴权下载");
        }
        finally { root.Delete(true); }
    }

    private static ApplicationsController Controller(PdfStore store, ApplicationPdfs pdfs,
        FormFileCollection? files = null)
    {
        var http = new DefaultHttpContext { User = CookieSessionEvents.CreateTicket(new(1, 1)) };
        if (files is not null)
        {
            http.Request.ContentType = "multipart/form-data; boundary=test";
            http.Request.Form = new FormCollection(null, files);
        }
        http.Features.Set(new AccountSession("测试学生", false,
            new HashSet<string> { "application.submit", "application.mine" }));
        return new ApplicationsController(store, pdfs)
        {
            ControllerContext = new() { HttpContext = http },
            TempData = new TempDataDictionary(http, new EmptyTempDataProvider())
        };
    }

    private static string PathFor(ApplicationPdfs pdfs, Guid key) => Path.Combine(pdfs.Directory, key.ToString("N"));

    private sealed class EmptyTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class PdfStore : IApplicationStore
    {
        public int SubmitCalls { get; private set; }
        public int DownloadCalls { get; private set; }
        public Guid? SubmittedKey { get; private set; }
        public Guid? EditedKey { get; private set; }
        public long EditedId { get; private set; }
        public byte[]? EditedVersion { get; private set; }
        public Guid? EditResult { get; set; }
        public Guid? DownloadKey { get; set; }
        public Exception? SubmitFailure { get; set; }
        public Exception? EditFailure { get; set; }
        public Exception? DownloadFailure { get; set; }

        public Task SubmitAsync(SessionKey actor, long topicId, string statement, Guid? pdfKey, CancellationToken token)
        {
            SubmitCalls++;
            SubmittedKey = pdfKey;
            return SubmitFailure is null ? Task.CompletedTask : Task.FromException(SubmitFailure);
        }

        public Task<Guid?> EditStatementAsync(SessionKey actor, long applicationId, byte[] version, string statement,
            Guid? pdfKey, CancellationToken token)
        {
            EditedId = applicationId;
            EditedVersion = version;
            EditedKey = pdfKey;
            return EditFailure is null ? Task.FromResult(EditResult) : Task.FromException<Guid?>(EditFailure);
        }

        public Task<Guid?> PdfKeyAsync(SessionKey actor, long applicationId, CancellationToken token)
        {
            DownloadCalls++;
            return DownloadFailure is null ? Task.FromResult(DownloadKey) : Task.FromException<Guid?>(DownloadFailure);
        }

        public Task RecordExitAsync(SessionKey actor, long topicId, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();
        public Task ApproveAsync(SessionKey actor, long topicId, long applicationId, byte[] version,
            CancellationToken token) => throw new NotSupportedException();
        public Task RejectAsync(SessionKey actor, long topicId, long applicationId, byte[] version, string? reason,
            CancellationToken token) => throw new NotSupportedException();
        public Task<Roster> RosterAsync(SessionKey actor, long topicId, ApplicationFilter filter,
            CancellationToken token) => throw new NotSupportedException();
        public Task WithdrawAsync(SessionKey actor, long applicationId, byte[] version,
            CancellationToken token) => throw new NotSupportedException();
        public Task<MyResult?> ResultAsync(SessionKey actor, CancellationToken token) => throw new NotSupportedException();
        public Task<AdviseeList> AdviseesAsync(SessionKey actor, AdviseeFilter filter,
            CancellationToken token) => throw new NotSupportedException();
        public Task<ExitHistory> ExitHistoryAsync(SessionKey actor, ExitHistoryFilter filter,
            CancellationToken token) => throw new NotSupportedException();
        public Task<ApplicationList> MineAsync(SessionKey actor, ApplicationFilter filter,
            CancellationToken token) => throw new NotSupportedException();
        public Task<AdmissionCorrectionList> AdmissionCorrectionsAsync(SessionKey actor,
            AdmissionCorrectionFilter filter, CancellationToken token) => throw new NotSupportedException();
        public Task CorrectAdmissionAsync(SessionKey actor, long applicationId, byte[] version, bool confirmed,
            string reason, CancellationToken token) => throw new NotSupportedException();
    }
}
