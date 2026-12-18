using System;
using System.IO;
using Asv.Common;
using Asv.Mavlink.Common;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Asv.Mavlink.Shell;

public sealed class MissionPreset
{
    public string Name { get; set; } = string.Empty;
    public MissionPresetItem[] Items { get; set; } = [];
}

public sealed class MissionPresetItem
{
    public MavCmd Command { get; set; } = MavCmd.MavCmdNavWaypoint;
    public MavFrame Frame { get; set; } = MavFrame.MavFrameGlobalRelativeAltInt;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? OffsetNorthMeters { get; set; }
    public double? OffsetEastMeters { get; set; }
    public double Altitude { get; set; }
    public bool AutoContinue { get; set; } = true;
    public float Param1 { get; set; }
    public float Param2 { get; set; }
    public float Param3 { get; set; }
    public float Param4 { get; set; }
}

public static class MissionPresetLoader
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        MissingMemberHandling = MissingMemberHandling.Error,
        Converters = { new StringEnumConverter() },
    };

    public static MissionPreset Load(string path)
    {
        var resolvedPath = ResolvePath(path);
        var json = File.ReadAllText(resolvedPath);
        var preset = JsonConvert.DeserializeObject<MissionPreset>(json, JsonSettings);
        if (preset?.Items is not { Length: > 0 })
        {
            throw new InvalidOperationException($"Mission preset '{resolvedPath}' is empty or invalid.");
        }

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            preset.Name = Path.GetFileNameWithoutExtension(resolvedPath);
        }

        return preset;
    }

    public static void ApplyTo(
        MissionPreset preset,
        IMissionClientEx missionClient,
        GeoPoint origin,
        bool includeHome
    )
    {
        missionClient.ClearLocal();

        if (includeHome)
        {
            var homeItem = missionClient.Create();
            homeItem.Command.Value = MavCmd.MavCmdNavWaypoint;
            homeItem.Frame.Value = MavFrame.MavFrameGlobalInt;
            homeItem.Location.Value = origin;
            homeItem.AutoContinue.Value = true;
            homeItem.Current.Value = false;
            homeItem.MissionType.Value = MavMissionType.MavMissionTypeMission;
        }

        foreach (var presetItem in preset.Items)
        {
            var item = missionClient.Create();
            item.Command.Value = presetItem.Command;
            item.Frame.Value = presetItem.Frame;
            item.Location.Value = ResolveLocation(presetItem, origin);
            item.AutoContinue.Value = presetItem.AutoContinue;
            item.Current.Value = false;
            item.MissionType.Value = MavMissionType.MavMissionTypeMission;
            item.Param1.Value =
                includeHome && presetItem.Command == MavCmd.MavCmdDoJump
                    ? presetItem.Param1 + 1
                    : presetItem.Param1;
            item.Param2.Value = presetItem.Param2;
            item.Param3.Value = presetItem.Param3;
            item.Param4.Value = presetItem.Param4;
        }
    }

    private static string ResolvePath(string path)
    {
        if (File.Exists(path))
        {
            return path;
        }

        var baseDir = AppContext.BaseDirectory;
        var relativeToBase = Path.Combine(baseDir, path);
        if (File.Exists(relativeToBase))
        {
            return relativeToBase;
        }

        var presetFileName = Path.HasExtension(path) ? path : $"{path}.json";
        var bundledPath = Path.Combine(baseDir, "Resources", "Missions", presetFileName);
        if (File.Exists(bundledPath))
        {
            return bundledPath;
        }

        throw new FileNotFoundException($"Mission preset '{path}' was not found.", path);
    }

    private static GeoPoint ResolveLocation(MissionPresetItem item, GeoPoint origin)
    {
        if (item.OffsetNorthMeters.HasValue || item.OffsetEastMeters.HasValue)
        {
            var north = item.OffsetNorthMeters ?? 0.0;
            var east = item.OffsetEastMeters ?? 0.0;
            var distance = double.Hypot(north, east);
            if (distance <= 0.0)
            {
                return origin.SetAltitude(item.Altitude);
            }

            var azimuth = (GeoMath.RadiansToDegrees(Math.Atan2(east, north)) + 360.0) % 360.0;
            return origin.RadialPoint(distance, azimuth).SetAltitude(item.Altitude);
        }

        return new GeoPoint(item.Latitude ?? 0.0, item.Longitude ?? 0.0, item.Altitude);
    }
}
