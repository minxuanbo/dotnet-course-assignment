namespace Graduation.Web;

public sealed class ApplicationPdfs
{
    private const long MaximumLength = 5 * 1024 * 1024;

    public string Directory { get; }

    public ApplicationPdfs(string directory, string? webRoot = null)
    {
        var fullPath = Path.GetFullPath(directory);
        if (!string.IsNullOrWhiteSpace(webRoot))
        {
            var publicRoot = Path.GetFullPath(webRoot);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var prefix = Path.EndsInDirectorySeparator(publicRoot)
                ? publicRoot
                : publicRoot + Path.DirectorySeparatorChar;
            if (string.Equals(fullPath, publicRoot, comparison) || fullPath.StartsWith(prefix, comparison))
                throw new ArgumentException("报名附件目录不能位于站点静态目录内。", nameof(directory));
        }
        Directory = fullPath;
    }

    public static async Task<bool> IsValidAsync(IFormFile file, CancellationToken token)
    {
        if (file.Length is < 5 or > MaximumLength ||
            !string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(file.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            return false;

        using var source = file.OpenReadStream();
        var header = new byte[5];
        try
        {
            await source.ReadExactlyAsync(header, token);
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        return header.AsSpan().SequenceEqual("%PDF-"u8);
    }

    private string PathFor(Guid key) => Path.Combine(Directory, key.ToString("N"));

    public FileStream Open(Guid key) =>
        new(PathFor(key), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    public async Task SaveAsync(IFormFile pdf, Func<Guid, Task<Guid?>> commit, CancellationToken token)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var key = Guid.NewGuid();
        var path = PathFor(key);
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Guid? previous;
        try
        {
            await using (output)
                await pdf.CopyToAsync(output, token);
            token.ThrowIfCancellationRequested();
            previous = await commit(key);
        }
        catch
        {
            File.Delete(path);
            throw;
        }

        if (previous.HasValue && previous.Value != key) File.Delete(PathFor(previous.Value));
    }
}
