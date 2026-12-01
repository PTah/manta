using System.Globalization;

namespace Manta.Services;

/// <summary>Даты в российском формате: DD/MM/YYYY и DDMMYYYY.</summary>
public static class RuDate
{
    public static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public const string Date = "dd/MM/yyyy";
    public const string DateTime = "dd/MM/yyyy HH:mm:ss";
    public const string DateTimeMs = "dd/MM/yyyy HH:mm:ss.fff";
    public const string FileStamp = "ddMMyyyy";

    public static string FormatDate(DateTime value) => value.ToString(Date, Ru);

    public static string FormatDateTime(DateTime value) => value.ToString(DateTime, Ru);

    public static string FormatDateTimeMs(DateTime value) => value.ToString(DateTimeMs, Ru);

    public static string FormatFileStamp(DateTime value) => value.ToString(FileStamp, Ru);

    public static string NowDate() => FormatDate(DateTime.Now);

    public static string NowDateTimeMs() => FormatDateTimeMs(DateTime.Now);

    public static string TodayFileStamp() => FormatFileStamp(DateTime.Now);
}
