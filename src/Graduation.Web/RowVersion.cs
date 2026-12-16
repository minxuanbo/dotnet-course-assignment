using System.Buffers;

namespace Graduation.Web;

internal static class RowVersion
{
    public static byte[]? ParseHex(string? value)
    {
        if (value?.Length != 16)
            return null;

        var bytes = new byte[8];
        return Convert.FromHexString(value.AsSpan(), bytes, out _, out _) == OperationStatus.Done
            ? bytes : null;
    }
}
