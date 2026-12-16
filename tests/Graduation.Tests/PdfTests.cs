using Graduation.Web;
using Graduation.Application.Applications;
using Graduation.Infrastructure.Applications;
using Graduation.Web.Authentication;
using Graduation.Web.Controllers;
using Microsoft.AspNetCore.Http;
using static AuthHttpClient;

internal static class PdfTests
{
    private static FormFile FilePart(byte[] data, string name = "个人材料.PDF", string type = "application/pdf") =>
        new(new MemoryStream(data), 0, data.Length, "pdf", name) { Headers = new HeaderDictionary(), ContentType = type };

    public static async Task InvalidUploadsAsync()
    {
        var pdf = "%PDF-1.7\n%%EOF"u8.ToArray();
        var large = new byte[5242881];
        pdf.CopyTo(large, 0);
        foreach (var files in new FormFileCollection[] {
            new() { FilePart(pdf, type: "text/plain") }, new() { FilePart(pdf, "材料.pdf.exe") },
            new() { FilePart("other%PDF-"u8.ToArray()) }, new() { FilePart([]) },
            new() { FilePart(large) }, new() { FilePart(pdf), FilePart(pdf) } })
        {
            var http = new DefaultHttpContext { User = CookieSessionEvents.CreateTicket(new(1, 1)) };
            http.Request.ContentType = "multipart/form-data";
            http.Request.Form = new FormCollection(null, files);
            var controller = new ApplicationsController(new SqlApplicationStore(null),
                new ApplicationPdfs(Path.Combine(Path.GetTempPath(), "graduation-test-pdfs")))
            {
                ControllerContext = new() { HttpContext = http }
            };
            await controller.Submit(1, "陈述", default);
            Require(http.Response.StatusCode == 400, $"无效附件应在写入前拒绝，实际 {http.Response.StatusCode}。");
        }
        Console.WriteLine("PASS 附件 MIME、扩展、文件头、空文件、超限和多文件校验");
    }

    public static async Task StorageAsync()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new ApplicationPdfs(root.FullName);
            var limit = new byte[5242880];
            "%PDF-1.7"u8.CopyTo(limit);
            var first = FilePart(limit, "../用户输入.PDF");
            Require(await ApplicationPdfs.IsValidAsync(first, default), "恰好 5 MB 应允许。");
            Guid current = default;
            await storage.SaveAsync(first, key =>
            {
                current = key;
                return Task.FromResult<Guid?>(null);
            }, default);
            var original = root.GetFiles("*", SearchOption.AllDirectories).Single();
            Require(current != Guid.Empty && !original.Name.Contains("用户输入") && original.Length == 5242880,
                "存储名称由服务器生成，内容完整。");
            var next = FilePart("%PDF-1.4\n%%EOF"u8.ToArray());
            try
            {
                await storage.SaveAsync(next, _ => throw new RegistrationException(ApplicationFailure.Changed), default);
                throw new InvalidOperationException("必须传播版本冲突。");
            }
            catch (RegistrationException e) when (e.Failure == ApplicationFailure.Changed) { }
            Require(root.GetFiles("*", SearchOption.AllDirectories).Single().FullName == original.FullName,
                "编辑失败只能保留原附件。");
            using var download = storage.Open(current);
            await storage.SaveAsync(next, _ => Task.FromResult<Guid?>(current), default);
            download.Dispose();
            Require(!File.Exists(original.FullName) && root.GetFiles("*", SearchOption.AllDirectories).Single().Length == next.Length,
                "替换应清除旧文件，即使旧文件正在下载。");
            Console.WriteLine("PASS 5 MB 边界、随机命名、冲突回收、下载中替换清理");
        }
        finally { root.Delete(true); }
    }
}
