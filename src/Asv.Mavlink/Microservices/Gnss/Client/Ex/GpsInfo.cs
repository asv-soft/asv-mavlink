using System;
using Asv.Mavlink.Common;


namespace Asv.Mavlink;

/// <summary>
/// Represents a parsed snapshot of GNSS receiver status.
/// </summary>
public class GpsInfo
{
    private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Default <see cref="GpsInfo"/> instance with <see cref="FixType"/> set to <see cref="GpsFixType.GpsFixTypeNoGps"/>.
    /// </summary>
    public static GpsInfo NoGps => new();
    
    private GpsInfo()
    {
        FixType = GpsFixType.GpsFixTypeNoGps;
    }
    
    /// <summary>
    /// Initializes a new <see cref="GpsInfo"/> instance from a <see cref="GpsRawIntPayload"/>.
    /// </summary>
    /// <param name="rawGps">Raw payload from a GPS_RAW_INT message.</param>
    public GpsInfo(GpsRawIntPayload rawGps)
    {
        if (rawGps.FixType == GpsFixType.GpsFixTypeNoGps) return;
        if (Enum.IsDefined(typeof(GpsFixType), rawGps.FixType) == false) return;


        Vdop = rawGps.Epv == ushort.MaxValue ? (double?)null : rawGps.Epv / 100D;
        Hdop = rawGps.Eph == ushort.MaxValue ? (double?)null : rawGps.Eph / 100D;
        Pdop = Hdop.HasValue && Vdop.HasValue
            ? Math.Sqrt(Hdop.Value * Hdop.Value + Vdop.Value * Vdop.Value)
            : null;
        AltitudeMsl = rawGps.Alt / 1000D;
        AltitudeEllipsoid = rawGps.AltEllipsoid / 1000D;
        CourseOverGround = rawGps.Cog / 100D;

        FixType = rawGps.FixType;
        SatellitesVisible = rawGps.SatellitesVisible;
        var num = (long)(rawGps.TimeUsec * (double)1000 + (rawGps.TimeUsec >= 0.0 ? 0.5 : -0.5));
        if (num is > -315537897600000L and < 315537897600000L && rawGps.TimeUsec < 253402967000)
        {
            Time = Epoch.AddSeconds(rawGps.TimeUsec);
        }

    }

    /// <summary>
    /// Initializes a new <see cref="GpsInfo"/> instance from a <see cref="Gps2RawPayload"/>.
    /// </summary>
    /// <param name="rawGps">Raw payload from a GPS2_RAW message.</param>
    public GpsInfo(Gps2RawPayload rawGps)
    {
        if (rawGps.FixType == GpsFixType.GpsFixTypeNoGps) return;
        if (Enum.IsDefined(typeof(GpsFixType), rawGps.FixType) == false) return;

        Vdop = rawGps.Epv == ushort.MaxValue ? (double?)null : rawGps.Epv / 100D;
        Hdop = rawGps.Eph == ushort.MaxValue ? (double?)null : rawGps.Eph / 100D;
        Pdop = Hdop.HasValue && Vdop.HasValue
            ? Math.Sqrt(Hdop.Value * Hdop.Value + Vdop.Value * Vdop.Value)
            : null;
        AltitudeMsl = rawGps.Alt / 1000D;

        CourseOverGround = rawGps.Cog / 100D;
        FixType = rawGps.FixType;
        SatellitesVisible = rawGps.SatellitesVisible;

        // check because sometime argument out of range exception
        var num = (long)(rawGps.TimeUsec * (double)1000 + (rawGps.TimeUsec >= 0.0 ? 0.5 : -0.5));
        if (num > -315537897600000L && num < 315537897600000L)
        {
            Time = Epoch.AddSeconds(rawGps.TimeUsec);
        }

    }

    /// <summary>
    /// Course over ground in degrees (<c>Cog / 100</c>).
    /// </summary>
    public double CourseOverGround { get; set; }

    /// <summary>
    /// Altitude above the WGS84/EGM96 ellipsoid in meters (<c>AltEllipsoid / 1000</c> when populated), or <c>null</c> when not populated.
    /// </summary>
    public double? AltitudeEllipsoid { get; }

    /// <summary>
    /// Altitude above mean sea level (MSL) in meters (<c>Alt / 1000</c>).
    /// </summary>
    public double AltitudeMsl { get; }

    /// <summary>
    /// Current GPS fix type.
    /// </summary>
    public GpsFixType FixType { get; }

    /// <summary>
    /// Number of visible satellites reported by the receiver.
    /// </summary>
    public int SatellitesVisible { get; }

    /// <summary>
    /// Timestamp associated with the GNSS reading.
    /// </summary>
    public DateTime Time { get; }

    /// <summary>
    /// Horizontal dilution of precision (<c>Eph / 100</c>), or <c>null</c> when <c>Eph == ushort.MaxValue</c>.
    /// </summary>
    public double? Hdop { get; }

    /// <summary>
    /// Quality rating for <see cref="Hdop"/>.
    /// </summary>
    public DopStatusEnum HdopStatus => GpsInfoHelper.GetDopStatus(Hdop);

    /// <summary>
    /// Position (3D) dilution of precision computed as <c>sqrt(Hdop^2 + Vdop^2)</c>, or <c>null</c> when either <see cref="Hdop"/> or <see cref="Vdop"/> is <c>null</c>.
    /// </summary>
    public double? Pdop { get; }

    /// <summary>
    /// Quality rating for <see cref="Pdop"/>.
    /// </summary>
    public DopStatusEnum PdopStatus => GpsInfoHelper.GetDopStatus(Pdop);

    /// <summary>
    /// Vertical dilution of precision (<c>Epv / 100</c>), or <c>null</c> when <c>Epv == ushort.MaxValue</c>.
    /// </summary>
    public double? Vdop { get; }

    /// <summary>
    /// Quality rating for <see cref="Vdop"/>.
    /// </summary>
    public DopStatusEnum VdopStatus => GpsInfoHelper.GetDopStatus(Vdop);
}

/// <summary>
/// Classifies a numeric dilution of precision (DOP) value into a human-readable quality level.
/// https://en.wikipedia.org/wiki/Dilution_of_precision_(navigation)
/// </summary>
public enum DopStatusEnum
{
    /// <summary>
    /// DOP value is <c>null</c> (not available).
    /// </summary>
    Unknown,

    /// <summary>
    /// <c>DOP &lt;= 1</c>. Highest confidence level, suitable for applications requiring maximum precision.
    /// </summary>
    Ideal,

    /// <summary>
    /// <c>1 &lt; DOP &lt;= 2</c>. Accurate enough for almost all applications.
    /// </summary>
    Excellent,

    /// <summary>
    /// <c>2 &lt; DOP &lt;= 5</c>. Minimum level suitable for reliable navigation decisions.
    /// </summary>
    Good,

    /// <summary>
    /// <c>5 &lt; DOP &lt;= 10</c>. Usable for calculations, though fix quality could be improved.
    /// </summary>
    Moderate,

    /// <summary>
    /// <c>10 &lt; DOP &lt;= 20</c>. Low confidence level; suitable only for rough location estimates.
    /// </summary>
    Fair,

    /// <summary>
    /// <c>DOP &gt; 20</c>. Low accuracy; measurements should generally be discarded.
    /// </summary>
    Poor,
}
