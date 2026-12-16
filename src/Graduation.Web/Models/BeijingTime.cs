using System.Globalization;

namespace Graduation.Web.Models;

public static class BeijingTime
{
    public const string DisplayFormat = "yyyy-MM-dd HH:mm";
    public static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static string Format(DateTime utc) =>
        utc.Add(Offset).ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string Format(DateTime utc, string format) =>
        utc.Add(Offset).ToString(format, CultureInfo.InvariantCulture);
}
