using System.Globalization;

namespace Manta.Services;

/// <summary>Даты в российском формате: DD/MM/YYYY и DDMMYYYY.</summary>
public static class RuDate
{
    public static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public const string DatePattern = "dd/MM/yyyy";
    public const string DateTimePattern = "dd/MM/yyyy HH:mm:ss";
    public const string DateTimeMsPattern = "dd/MM/yyyy HH:mm:ss.fff";
    public const string FileStampPattern = "ddMMyyyy";

    public static string FormatDate(System.DateTime value) => value.ToString(DatePattern, Ru);

    public static string FormatDateTime(System.DateTime value) => value.ToString(DateTimePattern, Ru);

    public static string FormatDateTimeMs(System.DateTime value) => value.ToString(DateTimeMsPattern, Ru);

    public static string FormatFileStamp(System.DateTime value) => value.ToString(FileStampPattern, Ru);

    public static string NowDate() => FormatDate(System.DateTime.Now);

    public static string NowDateTimeMs() => FormatDateTimeMs(System.DateTime.Now);

    public static string TodayFileStamp() => FormatFileStamp(System.DateTime.Now);
}
