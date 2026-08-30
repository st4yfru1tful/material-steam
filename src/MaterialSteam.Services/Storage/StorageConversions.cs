using System.Globalization;

namespace MaterialSteam.Services.Storage;

internal static class StorageConversions
{
    public static string ToDatabaseText(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset FromDatabaseText(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    public static object ToDatabaseValue(DateTimeOffset? value) =>
        value is null ? DBNull.Value : ToDatabaseText(value.Value);

    public static uint ReadAppId(long value) => checked((uint)value);

    public static void ValidateAppId(uint appId)
    {
        if (appId == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(appId), "Steam app IDs must be greater than zero.");
        }
    }
}
