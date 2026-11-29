namespace TakeAFlight.App.Services;

public sealed record ThemeSnapshot(
    string Background,
    string Panel,
    string Raised,
    string Border,
    string Text,
    string Muted,
    string Accent,
    string Gold,
    string MapOcean,
    string MapLand,
    string Phase,
    bool IsDark);

public static class TimeTheme
{
    private static readonly ThemeSnapshot Day = new(
        "#F6F8F9", "#FFFFFF", "#F0F4F5", "#D9E3E6", "#162A33", "#6E828C",
        "#168C7C", "#B97B25", "#EAF2F4", "#D7E5E8", "Daylight", false);

    private static readonly ThemeSnapshot Golden = new(
        "#F7E9DC", "#FFF9F3", "#F4E4D6", "#E3C8B4", "#4A2E25", "#8A6758",
        "#C96C3D", "#A85432", "#F3E4D7", "#E8CFB8", "Golden hour", false);

    private static readonly ThemeSnapshot Blue = new(
        "#DDE7F7", "#F4F7FD", "#D5E0F2", "#C1D0E8", "#23324D", "#65789A",
        "#4D78B5", "#B17645", "#DCE7F6", "#C4D3E8", "Blue hour", false);

    private static readonly ThemeSnapshot Night = new(
        "#171322", "#241C35", "#302540", "#4A3B61", "#F3EEFF", "#B8ACD1",
        "#C5A4FF", "#E3B87A", "#171329", "#352B4B", "Night", true);

    public static ThemeSnapshot Create(DateTime localTime, double latitude, double longitude,
        double utcOffset, bool followLocalTime)
    {
        if (!followLocalTime)
            return Day;
        var elevation = SolarElevation(localTime, latitude, longitude, utcOffset);
        var palette = elevation < -6 ? Mix(Night, Blue, (elevation + 18) / 12)
            : elevation < -0.83 ? Mix(Blue, Blue, 0)
            : elevation < 0 ? Mix(Blue, Golden, (elevation + 0.83) / 0.83)
            : elevation < 8 ? Mix(Golden, Day, elevation / 8)
            : Day;
        return palette with
        {
            Phase = elevation < -6 ? "Night" : elevation < -0.83 ? "Blue hour" : elevation < 8 ? "Golden hour" : "Daylight",
            IsDark = elevation < -6
        };
    }

    private static double SolarElevation(DateTime localTime, double latitude, double longitude, double utcOffset)
    {
        var day = localTime.DayOfYear;
        var gamma = 2 * Math.PI / 365 * (day - 1 + (localTime.Hour - 12) / 24);
        var equationOfTime = 229.18 * (0.000075 + 0.001868 * Math.Cos(gamma) -
            0.032077 * Math.Sin(gamma) - 0.014615 * Math.Cos(2 * gamma) - 0.040849 * Math.Sin(2 * gamma));
        var declination = 0.006918 - 0.399912 * Math.Cos(gamma) + 0.070257 * Math.Sin(gamma) -
            0.006758 * Math.Cos(2 * gamma) + 0.000907 * Math.Sin(2 * gamma) -
            0.002697 * Math.Cos(3 * gamma) + 0.00148 * Math.Sin(3 * gamma);
        var timeOffset = equationOfTime + 4 * longitude - 60 * utcOffset;
        var trueSolarMinutes = localTime.Hour * 60 + localTime.Minute + localTime.Second / 60.0 + timeOffset;
        var hourAngle = (trueSolarMinutes / 4 - 180) * Math.PI / 180;
        var latitudeRadians = latitude * Math.PI / 180;
        var cosineZenith = Math.Sin(latitudeRadians) * Math.Sin(declination) +
            Math.Cos(latitudeRadians) * Math.Cos(declination) * Math.Cos(hourAngle);
        return 90 - Math.Acos(Math.Clamp(cosineZenith, -1, 1)) * 180 / Math.PI;
    }

    private static ThemeSnapshot Mix(ThemeSnapshot first, ThemeSnapshot second, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return new ThemeSnapshot(
            Mix(first.Background, second.Background, amount),
            Mix(first.Panel, second.Panel, amount),
            Mix(first.Raised, second.Raised, amount),
            Mix(first.Border, second.Border, amount),
            Mix(first.Text, second.Text, amount),
            Mix(first.Muted, second.Muted, amount),
            Mix(first.Accent, second.Accent, amount),
            Mix(first.Gold, second.Gold, amount),
            Mix(first.MapOcean, second.MapOcean, amount),
            Mix(first.MapLand, second.MapLand, amount),
            first.Phase,
            first.IsDark || second.IsDark);
    }

    private static string Mix(string first, string second, double amount)
    {
        var a = Convert.FromHexString(first.TrimStart('#'));
        var b = Convert.FromHexString(second.TrimStart('#'));
        return $"#{(byte)(a[0] + (b[0] - a[0]) * amount):X2}" +
               $"{(byte)(a[1] + (b[1] - a[1]) * amount):X2}" +
               $"{(byte)(a[2] + (b[2] - a[2]) * amount):X2}";
    }
}
