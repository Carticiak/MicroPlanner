using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// Groups ArduPilot parameters into folders by name prefix (ARMING_, BATT_, SERVO3_ ...), the way
    /// Mission Planner's parameter tree does, with numbered instances (SERVO1..16, RC1..16) sharing one folder.
    /// </summary>
    public static class ParamFolders
    {
        static readonly Dictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ACRO", "Acro mode" },
            { "ADSB", "ADS-B" },
            { "AFS", "Advanced failsafe" },
            { "AHRS", "AHRS (attitude estimation)" },
            { "ARMING", "Arming" },
            { "ARSPD", "Airspeed sensor" },
            { "AUTOTUNE", "Autotune" },
            { "AVD", "Avoidance" },
            { "BARO", "Barometer" },
            { "BATT", "Battery monitor" },
            { "BRD", "Board" },
            { "BTN", "Buttons" },
            { "CAM", "Camera" },
            { "CAN", "CAN bus" },
            { "COMPASS", "Compass" },
            { "CRUISE", "Cruise mode" },
            { "EAHRS", "External AHRS" },
            { "EFI", "Fuel injection" },
            { "EK2", "EKF2" },
            { "EK3", "EKF3" },
            { "ESC", "ESC" },
            { "FENCE", "Geofence" },
            { "FLAP", "Flaps" },
            { "FLOW", "Optical flow" },
            { "FLTMODE", "Flight modes" },
            { "FS", "Failsafe" },
            { "GCS", "Ground station" },
            { "GLIDE", "Glide slope" },
            { "GPS", "GPS" },
            { "GRIP", "Gripper" },
            { "GUIDED", "Guided mode" },
            { "INS", "IMU (gyros & accels)" },
            { "KFF", "Feed-forward" },
            { "LAND", "Landing" },
            { "LEVEL", "Level" },
            { "LIM", "Attitude limits" },
            { "LOG", "Logging" },
            { "MIS", "Mission" },
            { "MIXING", "Mixing" },
            { "MNT", "Gimbal mount" },
            { "MSP", "MSP / DisplayPort" },
            { "NAVL1", "L1 navigation" },
            { "NTF", "LEDs & buzzer" },
            { "OSD", "On-screen display" },
            { "PLND", "Precision landing" },
            { "PTCH", "Pitch tuning" },
            { "PTCH2SRV", "Pitch tuning (old)" },
            { "Q", "QuadPlane / VTOL" },
            { "RALLY", "Rally points" },
            { "RC", "RC inputs" },
            { "RCMAP", "RC channel mapping" },
            { "RELAY", "Relays" },
            { "RLL", "Roll tuning" },
            { "RLL2SRV", "Roll tuning (old)" },
            { "RNGFND", "Rangefinder" },
            { "RPM", "RPM sensor" },
            { "RSSI", "RSSI" },
            { "RTL", "Return to launch" },
            { "SCHED", "Scheduler" },
            { "SCR", "Lua scripting" },
            { "SERIAL", "Serial ports" },
            { "SERVO", "Servo outputs" },
            { "SOAR", "Soaring" },
            { "SR0", "Telemetry rates (port 0)" },
            { "SR1", "Telemetry rates (port 1)" },
            { "SR2", "Telemetry rates (port 2)" },
            { "SR3", "Telemetry rates (port 3)" },
            { "STAB", "Stabilize" },
            { "STALL", "Stall prevention" },
            { "STAT", "Statistics" },
            { "STEER2SRV", "Ground steering" },
            { "SYSID", "System ID" },
            { "TECS", "TECS (speed & height)" },
            { "TERRAIN", "Terrain" },
            { "THR", "Throttle" },
            { "TKOFF", "Takeoff" },
            { "TRIM", "Trims" },
            { "VTX", "Video transmitter" },
            { "WP", "Waypoints" },
            { "YAW", "Yaw tuning" },
            { "YAW2SRV", "Yaw tuning (old)" },
        };

        static readonly Regex Instance = new Regex(@"^([A-Z]+?)(\d+)$", RegexOptions.CultureInvariant);

        // prefixes where the digit is part of the name, not an instance number
        static readonly HashSet<string> KeepDigits = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EK2", "EK3", "SR0", "SR1", "SR2", "SR3", "SR4", "SR5", "SR6", "NAVL1", "PTCH2SRV", "RLL2SRV", "YAW2SRV", "STEER2SRV"
        };

        /// <summary>
        /// Folder key for a parameter name, e.g. ARMING_CHECK -> ARMING, SERVO3_FUNCTION -> SERVO, FORMAT_VERSION -> FORMAT.
        /// </summary>
        public static string FolderOf(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "OTHER";

            var us = name.IndexOf('_');
            if (us <= 0)
            {
                // numbered names with no underscore, e.g. FLTMODE1..6
                var whole = Instance.Match(name.ToUpperInvariant());
                return whole.Success ? whole.Groups[1].Value : "OTHER";
            }

            var prefix = name.Substring(0, us).ToUpperInvariant();

            if (KeepDigits.Contains(prefix))
                return prefix;

            var m = Instance.Match(prefix);
            if (m.Success && m.Groups[1].Value.Length >= 1)
                return m.Groups[1].Value;

            return prefix;
        }

        public static string TitleOf(string folder)
        {
            if (Titles.TryGetValue(folder ?? "", out var t))
                return t;
            return "";
        }

        /// <summary>
        /// Folders that hold a single parameter are merged into "OTHER" to keep the folder list short.
        /// </summary>
        public static Dictionary<string, string> Assign(IEnumerable<string> names)
        {
            var list = names.ToList();
            var raw = list.ToDictionary(n => n, FolderOf, StringComparer.OrdinalIgnoreCase);
            var counts = raw.Values.GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());

            return raw.ToDictionary(
                kv => kv.Key,
                kv => counts[kv.Value] == 1 && !Titles.ContainsKey(kv.Value) ? "OTHER" : kv.Value,
                StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Natural order: SERVO2_FUNCTION before SERVO10_FUNCTION.
        /// </summary>
        public sealed class NaturalComparer : IComparer<string>
        {
            public static readonly NaturalComparer Instance = new NaturalComparer();

            public int Compare(string a, string b)
            {
                if (ReferenceEquals(a, b)) return 0;
                if (a == null) return -1;
                if (b == null) return 1;

                int i = 0, j = 0;
                while (i < a.Length && j < b.Length)
                {
                    if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                    {
                        int si = i, sj = j;
                        while (i < a.Length && char.IsDigit(a[i])) i++;
                        while (j < b.Length && char.IsDigit(b[j])) j++;
                        var na = a.Substring(si, i - si).TrimStart('0');
                        var nb = b.Substring(sj, j - sj).TrimStart('0');
                        if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                        var c = string.CompareOrdinal(na, nb);
                        if (c != 0) return c;
                    }
                    else
                    {
                        var c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                        if (c != 0) return c;
                        i++;
                        j++;
                    }
                }

                return (a.Length - i).CompareTo(b.Length - j);
            }
        }
    }
}
