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

public readonly record struct SolarPosition(double Elevation, double Azimuth);

public static class TimeTheme
{
    private static readonly ThemeSnapshot Day = new(
        "#F6F8F9", "#FFFFFF", "#F0F4F5", "#D9E3E6", "#162A33", "#6E828C",
        "#168C7C", "#B97B25", "#EAF2F4", "#D7E5E8", "Daylight", false);

    private static readonly ThemeSnapshot Golden = new(
        "#F8E6B7", "#FFF9F3", "#F4E4D6", "#E3C8B4", "#4A2E25", "#8A6758",
        "#C96C3D", "#A85432", "#F3E3BB", "#E8D3A7", "Golden hour", false);

    private static readonly ThemeSnapshot Orange = Golden with
    {
        Background = "#F7C69D", MapOcean = "#EAB48B", MapLand = "#DFA27F"
    };

    private static readonly ThemeSnapshot Sunset = Golden with
    {
        Background = "#F4B4A5", MapOcean = "#DFA18E", MapLand = "#D49283"
    };
    private static readonly ThemeSnapshot Dusk = new(
        "#3C4B82", "#F2ECFA", "#E4DCF3", "#CEC3E7", "#302546", "#665780",
        "#9678D7", "#E7A37C", "#343C6B", "#505684", "Blue hour", false);

    private static readonly ThemeSnapshot Blue = new(
        "#9B85C3", "#F4F7FD", "#D5E0F2", "#C1D0E8", "#23324D", "#65789A",
        "#4D78B5", "#B17645", "#8574AE", "#A391C3", "Blue hour", false);

    private static readonly ThemeSnapshot Night = new(
        "#171322", "#241C35", "#302540", "#4A3B61", "#F3EEFF", "#B8ACD1",
        "#C5A4FF", "#E3B87A", "#171329", "#352B4B", "Night", true);

    public static ThemeSnapshot Create(DateTime localTime, double latitude, double longitude,
        double utcOffset, bool followLocalTime)
    {
        if (!followLocalTime)
            return Day;
        var elevation = GetSolarPosition(localTime, latitude, longitude, utcOffset).Elevation;
        var palette = elevation < -12 ? Mix(Night, Dusk, (elevation + 18) / 6)
            : elevation < -6 ? Mix(Dusk, Blue, (elevation + 12) / 6)
            : elevation < -0.83 ? Mix(Blue, Sunset, (elevation + 6) / 5.17)
            : elevation < 0.5 ? Mix(Sunset, Orange, (elevation + 0.83) / 1.33)
            : elevation < 3 ? Mix(Orange, Golden, (elevation - 0.5) / 2.5)
            : elevation < 8 ? Mix(Golden, Day, (elevation - 3) / 5)
            : Day;
        return palette with
        {
            Phase = elevation < -12 ? "Night" : elevation < -0.83 ? "Blue hour" : elevation < 8 ? "Golden hour" : "Daylight",
            IsDark = elevation < -12
        };
    }

    public static SolarPosition GetSolarPosition(DateTime localTime, double latitude, double longitude, double utcOffset)
    {
        var day = localTime.DayOfYear;
        var gamma = 2 * Math.PI / (DateTime.IsLeapYear(localTime.Year) ? 366 : 365) *
            (day - 1 + (localTime.TimeOfDay.TotalHours - 12) / 24);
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
        var elevation = 90 - Math.Acos(Math.Clamp(cosineZenith, -1, 1)) * 180 / Math.PI;
        var azimuth = Math.Atan2(Math.Sin(hourAngle),
            Math.Cos(hourAngle) * Math.Sin(latitudeRadians) - Math.Tan(declination) * Math.Cos(latitudeRadians));
        return new SolarPosition(elevation, (azimuth * 180 / Math.PI + 180) % 360);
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
