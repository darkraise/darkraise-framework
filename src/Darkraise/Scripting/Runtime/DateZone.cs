using System.Collections.Frozen;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The time zone a date is written in: the engine's own, one of the system's by its IANA name, or a fixed offset such as
/// "+05:30". The North American zones have the names en-US shows for them, and the other zones of the tables the long ones;
/// any other is named by its offset, as it is in en-US's short form.
/// </summary>
internal sealed class DateZone
{
    // null for a fixed offset.
    private readonly TimeZoneInfo? _zone;
    private readonly double _offset;

    // The IANA name the zone was asked by, or has.
    private readonly string _name = "";

    public DateZone(TimeZoneInfo zone)
        : this(zone, IanaName(zone.Id)) { }

    private DateZone(TimeZoneInfo zone, string name) => (_zone, _name, Id) = (zone, name, name);

    private DateZone(double offset)
    {
        _offset = offset;
        double minutes = Math.Abs(offset) / DateMath.MsPerMinute;
        Id = $"{(offset < 0 ? '-' : '+')}{DateText.Two(Math.Floor(minutes / 60))}:{DateText.Two(minutes % 60)}";
    }

    /// <summary>The identifier resolvedOptions gives.</summary>
    public string Id
    {
        get => IsUtc ? "UTC" : field;
        private init;
    }

    /// <summary>A form of timeZoneName.</summary>
    public enum Form
    {
        Short,
        Long,
        ShortOffset,
        LongOffset,
        ShortGeneric,
        LongGeneric,
    }

    // The zones .NET cannot find by their IANA names on Windows when the process has no culture data, with Windows' names.
    // The first of a Windows name stands for it.
    private static readonly (string Iana, string Windows)[] s_windows =
    [
        ("Pacific/Honolulu", "Hawaiian Standard Time"),
        ("America/Anchorage", "Alaskan Standard Time"),
        ("America/Los_Angeles", "Pacific Standard Time"),
        ("America/Vancouver", "Pacific Standard Time"),
        ("America/Tijuana", "Pacific Standard Time (Mexico)"),
        ("America/Denver", "Mountain Standard Time"),
        ("America/Edmonton", "Mountain Standard Time"),
        ("America/Phoenix", "US Mountain Standard Time"),
        ("America/Chicago", "Central Standard Time"),
        ("America/Winnipeg", "Central Standard Time"),
        ("America/Mexico_City", "Central Standard Time (Mexico)"),
        ("America/Regina", "Canada Central Standard Time"),
        ("America/New_York", "Eastern Standard Time"),
        ("America/Toronto", "Eastern Standard Time"),
        ("America/Detroit", "Eastern Standard Time"),
        ("America/Bogota", "SA Pacific Standard Time"),
        ("America/Lima", "SA Pacific Standard Time"),
        ("America/Caracas", "Venezuela Standard Time"),
        ("America/Halifax", "Atlantic Standard Time"),
        ("America/Santiago", "Pacific SA Standard Time"),
        ("America/St_Johns", "Newfoundland Standard Time"),
        ("America/Sao_Paulo", "E. South America Standard Time"),
        ("America/Argentina/Buenos_Aires", "Argentina Standard Time"),
        ("America/Buenos_Aires", "Argentina Standard Time"),
        ("Atlantic/Azores", "Azores Standard Time"),
        ("Atlantic/Reykjavik", "Greenwich Standard Time"),
        ("Europe/London", "GMT Standard Time"),
        ("Europe/Dublin", "GMT Standard Time"),
        ("Europe/Lisbon", "GMT Standard Time"),
        ("Africa/Casablanca", "Morocco Standard Time"),
        ("Europe/Berlin", "W. Europe Standard Time"),
        ("Europe/Amsterdam", "W. Europe Standard Time"),
        ("Europe/Oslo", "W. Europe Standard Time"),
        ("Europe/Rome", "W. Europe Standard Time"),
        ("Europe/Stockholm", "W. Europe Standard Time"),
        ("Europe/Vienna", "W. Europe Standard Time"),
        ("Europe/Zurich", "W. Europe Standard Time"),
        ("Europe/Paris", "Romance Standard Time"),
        ("Europe/Brussels", "Romance Standard Time"),
        ("Europe/Copenhagen", "Romance Standard Time"),
        ("Europe/Madrid", "Romance Standard Time"),
        ("Europe/Budapest", "Central Europe Standard Time"),
        ("Europe/Prague", "Central Europe Standard Time"),
        ("Europe/Belgrade", "Central Europe Standard Time"),
        ("Europe/Warsaw", "Central European Standard Time"),
        ("Africa/Lagos", "W. Central Africa Standard Time"),
        ("Europe/Bucharest", "GTB Standard Time"),
        ("Europe/Athens", "GTB Standard Time"),
        ("Europe/Kiev", "FLE Standard Time"),
        ("Europe/Kyiv", "FLE Standard Time"),
        ("Europe/Helsinki", "FLE Standard Time"),
        ("Europe/Sofia", "FLE Standard Time"),
        ("Africa/Cairo", "Egypt Standard Time"),
        ("Africa/Johannesburg", "South Africa Standard Time"),
        ("Asia/Jerusalem", "Israel Standard Time"),
        ("Europe/Istanbul", "Turkey Standard Time"),
        ("Europe/Moscow", "Russian Standard Time"),
        ("Africa/Nairobi", "E. Africa Standard Time"),
        ("Asia/Baghdad", "Arabic Standard Time"),
        ("Asia/Riyadh", "Arab Standard Time"),
        ("Asia/Tehran", "Iran Standard Time"),
        ("Asia/Dubai", "Arabian Standard Time"),
        ("Asia/Kabul", "Afghanistan Standard Time"),
        ("Asia/Karachi", "Pakistan Standard Time"),
        ("Asia/Kolkata", "India Standard Time"),
        ("Asia/Calcutta", "India Standard Time"),
        ("Asia/Colombo", "Sri Lanka Standard Time"),
        ("Asia/Kathmandu", "Nepal Standard Time"),
        ("Asia/Dhaka", "Bangladesh Standard Time"),
        ("Asia/Yangon", "Myanmar Standard Time"),
        ("Asia/Bangkok", "SE Asia Standard Time"),
        ("Asia/Ho_Chi_Minh", "SE Asia Standard Time"),
        ("Asia/Saigon", "SE Asia Standard Time"),
        ("Asia/Jakarta", "SE Asia Standard Time"),
        ("Asia/Shanghai", "China Standard Time"),
        ("Asia/Hong_Kong", "China Standard Time"),
        ("Asia/Singapore", "Singapore Standard Time"),
        ("Asia/Kuala_Lumpur", "Singapore Standard Time"),
        ("Asia/Manila", "Singapore Standard Time"),
        ("Asia/Taipei", "Taipei Standard Time"),
        ("Australia/Perth", "W. Australia Standard Time"),
        ("Asia/Seoul", "Korea Standard Time"),
        ("Asia/Tokyo", "Tokyo Standard Time"),
        ("Australia/Adelaide", "Cen. Australia Standard Time"),
        ("Australia/Darwin", "AUS Central Standard Time"),
        ("Australia/Brisbane", "E. Australia Standard Time"),
        ("Australia/Sydney", "AUS Eastern Standard Time"),
        ("Australia/Melbourne", "AUS Eastern Standard Time"),
        ("Australia/Hobart", "Tasmania Standard Time"),
        ("Pacific/Auckland", "New Zealand Standard Time"),
        ("Pacific/Fiji", "Fiji Standard Time"),
    ];

    private static readonly FrozenDictionary<string, (string Short, string Long)> s_named = Named(
        (
            "A",
            "Atlantic",
            "America/Anguilla America/Antigua America/Aruba America/Barbados America/Blanc-Sablon America/Curacao America/Dominica America/Glace_Bay America/Goose_Bay America/Grenada America/Guadeloupe America/Halifax America/Kralendijk America/Lower_Princes America/Marigot America/Martinique America/Moncton America/Montserrat America/Port_of_Spain America/Puerto_Rico America/Santo_Domingo America/St_Barthelemy America/St_Kitts America/St_Lucia America/St_Thomas America/St_Vincent America/Thule America/Tortola Atlantic/Bermuda Canada/Atlantic"
        ),
        (
            "AK",
            "Alaska",
            "America/Anchorage America/Juneau America/Metlakatla America/Nome America/Sitka America/Yakutat US/Alaska"
        ),
        (
            "C",
            "Central",
            "America/Bahia_Banderas America/Belize America/Chicago America/Chihuahua America/Costa_Rica America/El_Salvador America/Guatemala America/Indiana/Knox America/Indiana/Tell_City America/Managua America/Matamoros America/Menominee America/Merida America/Mexico_City America/Monterrey America/North_Dakota/Beulah America/North_Dakota/Center America/North_Dakota/New_Salem America/Ojinaga America/Rankin_Inlet America/Regina America/Resolute America/Swift_Current America/Tegucigalpa America/Winnipeg CST6CDT Canada/Central US/Central"
        ),
        (
            "E",
            "Eastern",
            "America/Cancun America/Cayman America/Coral_Harbour America/Detroit America/Fort_Wayne America/Grand_Turk America/Indiana/Indianapolis America/Indiana/Marengo America/Indiana/Petersburg America/Indiana/Vevay America/Indiana/Vincennes America/Indiana/Winamac America/Indianapolis America/Iqaluit America/Jamaica America/Kentucky/Louisville America/Kentucky/Monticello America/Louisville America/Nassau America/New_York America/Panama America/Port-au-Prince America/Toronto Canada/Eastern EST EST5EDT US/Eastern US/Michigan"
        ),
        ("H", "Hawaii-Aleutian", "HST Pacific/Honolulu US/Hawaii"),
        (
            "M",
            "Mountain",
            "America/Boise America/Cambridge_Bay America/Ciudad_Juarez America/Creston America/Dawson_Creek America/Denver America/Edmonton America/Fort_Nelson America/Inuvik America/Phoenix Canada/Mountain MST MST7MDT US/Arizona US/Mountain"
        ),
        ("P", "Pacific", "America/Los_Angeles America/Tijuana America/Vancouver Canada/Pacific PST8PDT US/Pacific")
    );

    private static FrozenDictionary<string, (string Short, string Long)> Named(
        params ReadOnlySpan<(string Short, string Long, string Ids)> families
    )
    {
        var named = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        foreach ((string shortName, string longName, string ids) in families)
        {
            foreach (string id in ids.Split(' '))
                named[id] = (shortName, longName);
        }
        return named.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    // The long names, standard and daylight saving time's, which en-US has for the other zones of Windows' names above.
    // Casablanca has none since 2018.
    private static readonly FrozenDictionary<string, (string Standard, string Daylight)> s_long = Named(
        ("Afghanistan Time", "Afghanistan Time", "Asia/Kabul"),
        ("Arabian Standard Time", "Arabian Daylight Time", "Asia/Baghdad Asia/Riyadh"),
        ("Argentina Standard Time", "Argentina Summer Time", "America/Argentina/Buenos_Aires America/Buenos_Aires"),
        ("Australian Central Standard Time", "Australian Central Daylight Time", "Australia/Adelaide Australia/Darwin"),
        (
            "Australian Eastern Standard Time",
            "Australian Eastern Daylight Time",
            "Australia/Brisbane Australia/Hobart Australia/Melbourne Australia/Sydney"
        ),
        ("Australian Western Standard Time", "Australian Western Daylight Time", "Australia/Perth"),
        ("Azores Standard Time", "Azores Summer Time", "Atlantic/Azores"),
        ("Bangladesh Standard Time", "Bangladesh Summer Time", "Asia/Dhaka"),
        ("Brasilia Standard Time", "Brasilia Summer Time", "America/Sao_Paulo"),
        (
            "Central European Standard Time",
            "Central European Summer Time",
            "Europe/Amsterdam Europe/Belgrade Europe/Berlin Europe/Brussels Europe/Budapest Europe/Copenhagen Europe/Madrid Europe/Oslo Europe/Paris Europe/Prague Europe/Rome Europe/Stockholm Europe/Vienna Europe/Warsaw Europe/Zurich"
        ),
        ("Chile Standard Time", "Chile Summer Time", "America/Santiago"),
        ("China Standard Time", "China Daylight Time", "Asia/Shanghai"),
        ("Colombia Standard Time", "Colombia Summer Time", "America/Bogota"),
        ("East Africa Time", "East Africa Time", "Africa/Nairobi"),
        (
            "Eastern European Standard Time",
            "Eastern European Summer Time",
            "Africa/Cairo Europe/Athens Europe/Bucharest Europe/Helsinki Europe/Kiev Europe/Kyiv Europe/Sofia"
        ),
        ("Fiji Standard Time", "Fiji Summer Time", "Pacific/Fiji"),
        ("Greenwich Mean Time", "Greenwich Mean Time", "Atlantic/Reykjavik"),
        ("Greenwich Mean Time", "British Summer Time", "Europe/London"),
        ("Greenwich Mean Time", "Irish Standard Time", "Europe/Dublin"),
        ("Gulf Standard Time", "Gulf Standard Time", "Asia/Dubai"),
        ("Hong Kong Standard Time", "Hong Kong Summer Time", "Asia/Hong_Kong"),
        ("India Standard Time", "India Standard Time", "Asia/Calcutta Asia/Colombo Asia/Kolkata"),
        ("Indochina Time", "Indochina Time", "Asia/Bangkok Asia/Ho_Chi_Minh Asia/Saigon"),
        ("Iran Standard Time", "Iran Daylight Time", "Asia/Tehran"),
        ("Israel Standard Time", "Israel Daylight Time", "Asia/Jerusalem"),
        ("Japan Standard Time", "Japan Daylight Time", "Asia/Tokyo"),
        ("Korean Standard Time", "Korean Daylight Time", "Asia/Seoul"),
        ("Malaysia Time", "Malaysia Time", "Asia/Kuala_Lumpur"),
        ("Moscow Standard Time", "Moscow Summer Time", "Europe/Moscow"),
        ("Myanmar Time", "Myanmar Time", "Asia/Yangon"),
        ("Nepal Time", "Nepal Time", "Asia/Kathmandu"),
        ("New Zealand Standard Time", "New Zealand Daylight Time", "Pacific/Auckland"),
        ("Newfoundland Standard Time", "Newfoundland Daylight Time", "America/St_Johns"),
        ("Pakistan Standard Time", "Pakistan Summer Time", "Asia/Karachi"),
        ("Peru Standard Time", "Peru Summer Time", "America/Lima"),
        ("Philippine Standard Time", "Philippine Daylight Time", "Asia/Manila"),
        ("Singapore Standard Time", "Singapore Standard Time", "Asia/Singapore"),
        ("South Africa Standard Time", "South Africa Standard Time", "Africa/Johannesburg"),
        ("Taiwan Standard Time", "Taiwan Daylight Time", "Asia/Taipei"),
        ("Türkiye Standard Time", "Türkiye Summer Time", "Europe/Istanbul"),
        ("Venezuela Time", "Venezuela Time", "America/Caracas"),
        ("West Africa Time", "West Africa Time", "Africa/Lagos"),
        (
            "Western European Standard Time",
            "Western European Summer Time",
            "Atlantic/Canary Atlantic/Faeroe Atlantic/Faroe Atlantic/Madeira Europe/Lisbon Portugal WET"
        ),
        ("Western Indonesia Time", "Western Indonesia Time", "Asia/Jakarta")
    );

    public bool IsUtc => _zone is not null && (_zone == TimeZoneInfo.Utc || IsUtcName(_zone.Id));

    /// <summary>The zone of a name a script gave, null when there is none: any letter case will do.</summary>
    public static DateZone? Find(string name)
    {
        // A lookup reads the system's zone data.
        Heap.Step(256);
        if (IsUtcName(name))
            return new DateZone(TimeZoneInfo.Utc);
        if (name is ['+' or '-', ..])
            return ParseOffset(name) is { } offset ? new DateZone(offset) : null;
        if (!IsZoneName(name))
            return null;
        string cased = TitleCase(name);
        return
            TimeZoneInfo.TryFindSystemTimeZoneById(name, out TimeZoneInfo? zone)
            || TimeZoneInfo.TryFindSystemTimeZoneById(cased, out zone)
            || (WindowsName(cased) is { } windows && TimeZoneInfo.TryFindSystemTimeZoneById(windows, out zone))
            ? new DateZone(zone, name) { Id = zone.Id.Contains('/') || !cased.Contains('/') ? zone.Id : cased }
            : null;
    }

    private static readonly string[] s_utc =
    [
        "UTC",
        "Etc/UTC",
        "GMT",
        "Etc/GMT",
        "Etc/UCT",
        "Etc/Zulu",
        "Etc/Universal",
        "Etc/Greenwich",
        "UCT",
        "Zulu",
        "Universal",
        "GMT0",
        "GMT+0",
        "GMT-0",
        "Etc/GMT0",
        "Etc/GMT+0",
        "Etc/GMT-0",
    ];

    // The zones whose time at no offset is not Greenwich's.
    private static readonly FrozenSet<string> s_notGreenwich = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "Africa/Casablanca",
        "Africa/El_Aaiun",
        "Atlantic/Azores",
        "Atlantic/Canary",
        "Atlantic/Faeroe",
        "Atlantic/Faroe",
        "Atlantic/Madeira",
        "Europe/Lisbon",
        "Portugal",
        "WET"
    );

    private static bool IsUtcName(string name) => s_utc.Contains(name, StringComparer.OrdinalIgnoreCase);

    // The system may look the name up as a path below its zone folder, which holds other files too.
    private static bool IsZoneName(string name)
    {
        const int Longest = 64;
        if (name.Length > Longest)
            return false;
        string[] parts = name.Split('/');
        return parts.Length <= 3
            && Array.TrueForAll(
                parts,
                part => part.Length > 0 && char.IsAsciiLetter(part[0]) && !part.AsSpan().ContainsAnyExcept(s_zoneCharacters)
            )
            && parts[0].ToUpperInvariant() is not ("POSIX" or "RIGHT" or "POSIXRULES" or "LOCALTIME" or "FACTORY");
    }

    private static readonly System.Buffers.SearchValues<char> s_zoneCharacters = System.Buffers.SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_+-"
    );

    private static string TitleCase(string name) =>
        string.Create(
            name.Length,
            name,
            static (cased, name) =>
            {
                bool start = true;
                for (int i = 0; i < cased.Length; i++)
                {
                    cased[i] = start ? char.ToUpperInvariant(name[i]) : char.ToLowerInvariant(name[i]);
                    start = !char.IsAsciiLetter(name[i]);
                }
            }
        );

    private static string? WindowsName(string iana)
    {
        foreach ((string name, string windows) in s_windows)
        {
            if (name == iana)
                return windows;
        }
        return null;
    }

    // A zone's name when it is not one of Windows', else the first that Windows' name has.
    private static string IanaName(string id)
    {
        foreach ((string iana, string windows) in s_windows)
        {
            if (windows == id)
                return iana;
        }
        return id;
    }

    // ±hh, ±hhmm and ±hh:mm, in milliseconds.
    private static double? ParseOffset(string name)
    {
        string digits = name.Length == 6 && name[3] == ':' ? string.Concat(name.AsSpan(1, 2), name.AsSpan(4)) : name[1..];
        if (digits.Length is not (2 or 4) || digits.AsSpan().ContainsAnyExceptInRange('0', '9'))
            return null;
        int hours = (digits[0] - '0') * 10 + digits[1] - '0';
        int minutes = digits.Length == 4 ? (digits[2] - '0') * 10 + digits[3] - '0' : 0;
        if (hours > 23 || minutes > 59)
            return null;
        double offset = hours * DateMath.MsPerHour + minutes * DateMath.MsPerMinute;
        return name[0] == '-' ? -offset : offset;
    }

    public double OffsetAt(double utc) => _zone is null ? _offset : Realm.OffsetAt(_zone, utc);

    /// <summary>The zone's name in en-US at a time.</summary>
    public string Name(double utc, Form form)
    {
        if (IsUtc && form is Form.Short or Form.Long)
            return form == Form.Short ? "UTC" : "Coordinated Universal Time";
        if (form is not (Form.ShortOffset or Form.LongOffset) && FamilyName(utc, form) is { } name)
            return name;
        double minutes = Math.Truncate(OffsetAt(utc) / DateMath.MsPerMinute);
        bool isLong = form is Form.Long or Form.LongOffset or Form.LongGeneric;
        if (minutes == 0 && form is Form.Short or Form.Long && !s_notGreenwich.Contains(_name))
            return form == Form.Short ? "GMT" : "Greenwich Mean Time";
        char sign = minutes < 0 ? '-' : '+';
        double hours = Math.Floor(Math.Abs(minutes) / 60);
        double rest = Math.Abs(minutes) % 60;
        return isLong ? $"GMT{sign}{DateText.Two(hours)}:{DateText.Two(rest)}"
            : rest == 0 ? $"GMT{sign}{(int)hours}"
            : $"GMT{sign}{(int)hours}:{DateText.Two(rest)}";
    }

    private string? FamilyName(double utc, Form form)
    {
        if (_zone is null)
            return null;
        bool daylight = Realm.IsDaylight(_zone, utc);
        if (form == Form.Long && s_long.TryGetValue(_name, out var names))
        {
            // The daylight half of Ireland's zone is its winter in the data of Linux and macOS, and its summer in Windows'.
            if (names.Daylight == "Irish Standard Time")
                daylight = OffsetAt(utc) > 0;
            return daylight ? names.Daylight : names.Standard;
        }
        if (!s_named.TryGetValue(_name, out var family))
            return null;
        // A zone that keeps one time all year has that time's name in the forms for both.
        if (form is Form.ShortGeneric or Form.LongGeneric && (daylight || HasDaylight(utc)))
            return form == Form.ShortGeneric ? family.Short + "T" : family.Long + " Time";
        return form is Form.Short or Form.ShortGeneric
            ? family.Short + (daylight ? "DT" : "ST")
            : family.Long + (daylight ? " Daylight Time" : " Standard Time");
    }

    private bool HasDaylight(double utc) =>
        Realm.IsDaylight(_zone!, utc - 182 * DateMath.MsPerDay) || Realm.IsDaylight(_zone!, utc + 182 * DateMath.MsPerDay);
}
