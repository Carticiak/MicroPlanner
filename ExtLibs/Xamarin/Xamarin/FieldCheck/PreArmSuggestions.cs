using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// A plain-language suggestion for one PreArm failure: what it usually means, what to check,
    /// and which parameters are related. Suggestions never change anything on the vehicle.
    /// </summary>
    public class PreArmSuggestion
    {
        public string Message { get; set; }
        public string Title { get; set; }
        public string Advice { get; set; }

        /// <summary>
        /// Parameter names or prefixes (a trailing '*' means "starts with").
        /// </summary>
        public List<string> Params { get; set; } = new List<string>();

        public bool IsKnown { get; set; }

        /// <summary>
        /// False for failures that need waiting or a physical fix rather than a parameter change.
        /// </summary>
        public bool Actionable { get; set; } = true;
    }

    public static class PreArmSuggestions
    {
        class Rule
        {
            public Regex Pattern;
            public string Title;
            public string Advice;
            public string[] Params;
            public bool Actionable = true;
        }

        static Rule R(string pattern, string title, string advice, params string[] parameters)
        {
            return new Rule
            {
                Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                Title = title,
                Advice = advice,
                Params = parameters
            };
        }

        /// <summary>
        /// A rule for a failure that needs waiting or a physical fix: listed, but no suggestion is offered.
        /// </summary>
        static Rule W(string pattern, string title, string advice, params string[] parameters)
        {
            var r = R(pattern, title, advice, parameters);
            r.Actionable = false;
            return r;
        }

        // Order matters: the first matching rule wins, so specific patterns come before general ones.
        static readonly Rule[] Rules =
        {
            // ---- power / USB-only ----
            W(@"board \(?[\d.]+v\)? out of range|board voltage|vbus|vservo",
                "Board voltage out of range",
                "The flight controller's supply voltage is outside its allowed range. On USB power alone this is common; plug in the flight battery and check the BEC/power module output.",
                "BRD_VBUS_MIN", "BRD_VSERVO_MIN"),

            // ---- battery ----
            R(@"battery.*(below minimum arming|min(imum)? arming)",
                "Battery below arming voltage",
                "The battery voltage is under the arming threshold. Charge or swap the pack. If the pack is full, check the voltage reading against a meter (BATT_VOLT_MULT) and the arming threshold.",
                "BATT_ARM_VOLT", "BATT_VOLT_MULT", "BATT_MONITOR", "BATT_LOW_VOLT"),
            R(@"battery.*(failsafe|low voltage|critical)",
                "Battery failsafe active",
                "A battery failsafe has triggered. Use a charged pack. If the reading looks wrong, check the voltage calibration and the failsafe thresholds.",
                "BATT_LOW_VOLT", "BATT_CRT_VOLT", "BATT_FS_LOW_ACT", "BATT_VOLT_MULT"),
            R(@"battery.*(unhealthy|not healthy)",
                "Battery monitor unhealthy",
                "The battery monitor isn't reporting. Check the power module wiring and that the monitor type and pins match your board.",
                "BATT_MONITOR", "BATT_VOLT_PIN", "BATT_CURR_PIN"),

            // ---- compass ----
            R(@"compass(es)? (not )?calibrat|compass \d? ?not calibrated",
                "Compass not calibrated",
                "Run a compass calibration (Mission Planner: Setup > Mandatory Hardware > Compass), away from metal and with the flight battery connected if the compass is on the GPS.",
                "COMPASS_OFS_*", "COMPASS_USE*", "COMPASS_ENABLE"),
            R(@"compass offsets too high|offsets too high",
                "Compass offsets too high",
                "The calibration found a large magnetic offset. Recalibrate away from metal; if it persists, move the compass away from wires, ESCs and the battery.",
                "COMPASS_OFS_*", "COMPASS_OFFS_MAX"),
            R(@"check mag field",
                "Magnetic field out of range",
                "The measured field strength is unusual for your location. Move away from cars, rebar and metal; check for interference from power wiring; recalibrate.",
                "COMPASS_OFS_*", "COMPASS_ORIENT*"),
            R(@"compasses inconsistent|compass.*inconsistent",
                "Compasses disagree",
                "Two compasses point different ways. Usually an external compass orientation is wrong or one compass sees interference. Check orientation, or stop using the bad one.",
                "COMPASS_ORIENT*", "COMPASS_USE*", "COMPASS_EXTERN*"),
            R(@"compass.*(not healthy|unhealthy)",
                "Compass not responding",
                "A compass isn't responding. Check the GPS/compass cable (I2C/DroneCAN) and power; on USB power alone an external compass may be unpowered.",
                "COMPASS_ENABLE", "COMPASS_USE*", "COMPASS_TYPEMASK"),

            // ---- accel / gyro / AHRS ----
            R(@"3d accel cal|accels? (not )?calibrat|accel.*calibration needed",
                "Accelerometer not calibrated",
                "Run the accelerometer calibration (Setup > Mandatory Hardware > Accel Calibration), then 'Calibrate Level' with the plane at its flying attitude.",
                "INS_ACCOFFS_*", "INS_ACCSCAL_*", "AHRS_TRIM_*"),
            W(@"accels? inconsistent",
                "Accelerometers disagree",
                "The IMUs disagree. Let the board warm up for a minute and keep it still; if it persists, recalibrate the accelerometers.",
                "INS_ACCOFFS_*", "INS_ACC2OFFS_*", "INS_USE*"),
            W(@"gyros? inconsistent|gyros? (still )?settling|gyro.*not healthy|gyros? not healthy",
                "Gyros not ready",
                "Keep the plane completely still and reboot so the gyros can calibrate at startup. Vibration or moving it during boot causes this.",
                "INS_GYR_CAL", "INS_GYROFFS_*", "INS_USE*"),
            W(@"ahrs.*(waiting|not started|initiali)|ekf\d? .*(waiting|initiali|not started)|need position estimate|position estimate",
                "AHRS still starting",
                "The attitude/position estimator hasn't finished starting. Wait 30-60 seconds with the plane still and the GPS outside with a clear view of the sky.",
                "AHRS_EKF_TYPE", "EK3_*", "AHRS_GPS_USE"),
            R(@"ahrs.*(not healthy|unhealthy)|ekf.*(variance|not healthy|unhealthy)|ekf3? .*bad|bad (ahrs|ekf)",
                "AHRS / EKF unhealthy",
                "The estimator reports a problem. Check the attitude display matches the plane, the compass is calibrated and the GPS has a good fix; high vibration also causes this.",
                "AHRS_EKF_TYPE", "AHRS_ORIENTATION", "EK3_*", "COMPASS_USE*"),
            R(@"ahrs.*orientation|board orientation",
                "Board orientation",
                "The flight controller orientation setting may not match how it's mounted. Tilt the plane and check the attitude display moves the right way.",
                "AHRS_ORIENTATION", "AHRS_TRIM_*"),

            // ---- GPS ----
            R(@"gps \d?:? ?(was )?not found|no gps|gps.*not detected",
                "GPS not found",
                "No GPS is detected. Check the cable and which serial port it's on (that port's protocol must be GPS), the baud rate, and that the GPS is powered (often not on USB power alone).",
                "GPS_TYPE", "GPS1_TYPE", "GPS_AUTO_CONFIG", "SERIAL*_PROTOCOL", "SERIAL*_BAUD"),
            W(@"need (3d|position)? ?fix|bad fix|gps.*no fix|waiting for (3d )?fix",
                "No GPS fix",
                "Wait for a 3D fix outdoors with a clear view of the sky. Cold starts can take a few minutes; check the satellite count below.",
                "GPS_TYPE", "GPS1_TYPE", "GPS_GNSS_MODE", "GPS1_GNSS_MODE"),
            W(@"hdop|gps.*accuracy|bad gps position|gps.*(position|horiz).*(bad|poor)|gps.*vert",
                "GPS accuracy too low",
                "The GPS position isn't accurate enough yet. Wait longer with a clear sky view and keep the GPS away from the video transmitter and other noise.",
                "GPS_GNSS_MODE", "GPS1_GNSS_MODE", "GPS_HDOP_GOOD"),
            W(@"gpss? (differ|inconsistent)|gps (blending|positions differ)",
                "GPS units disagree",
                "Two GPS units report different positions. Wait for both to settle, or check the second GPS setup.",
                "GPS_AUTO_SWITCH", "GPS2_TYPE", "GPS_TYPE2"),

            // ---- airspeed ----
            R(@"airspeed.*(not healthy|unhealthy)|airspeed \d? ?not healthy",
                "Airspeed sensor not responding",
                "The airspeed sensor isn't responding. Check its cable and type/bus settings. Many sensors run off the 5V rail and are unpowered on USB alone, so plug in the flight battery first.",
                "ARSPD_TYPE", "ARSPD_BUS", "ARSPD_USE", "ARSPD_PIN"),
            W(@"airspeed.*calibrat",
                "Airspeed calibration",
                "Airspeed zeroes at boot. Shield the pitot tube from wind (cover it loosely) and reboot, or run the preflight calibration with it covered.",
                "ARSPD_SKIP_CAL", "ARSPD_AUTOCAL", "ARSPD_RATIO"),

            // ---- baro ----
            W(@"baro.*(not healthy|unhealthy)|baro.*inconsistent|barometer",
                "Barometer problem",
                "A barometer is unhealthy or two disagree. Shield the board from wind and direct sun, let it warm up, and reboot.",
                "BARO_PRIMARY", "BARO_EXT_BUS", "BARO_OPTION"),

            // ---- RC ----
            R(@"radio failsafe|rc failsafe|waiting for rc|rc not (found|detected)|no rc|throttle below failsafe",
                "No RC signal",
                "The receiver isn't sending valid data. Turn on the transmitter, check binding, and check the receiver's serial port protocol (RCIN) and RC protocol settings.",
                "RC_PROTOCOLS", "SERIAL*_PROTOCOL", "THR_FAILSAFE", "THR_FS_VALUE"),
            R(@"rc\d* (min|max|trim)|rc not calibrated|rc.*calibrat",
                "RC calibration",
                "An RC channel's min/max/trim looks wrong. Run the radio calibration (Setup > Mandatory Hardware > Radio Calibration) moving every stick and switch to its limits.",
                "RC1_*", "RC2_*", "RC3_*", "RC4_*"),
            R(@"throttle.*(neutral|minimum|too high|not at min)|thr.*(fs|failsafe)",
                "Throttle position / failsafe value",
                "Throttle isn't at its low position, or the throttle failsafe value doesn't fit your radio. Lower the throttle stick; check the failsafe value is below your lowest throttle.",
                "RC3_MIN", "RC3_TRIM", "THR_FS_VALUE", "THR_FAILSAFE", "THR_MIN"),
            R(@"duplicate aux switch|aux switch",
                "Duplicate switch functions",
                "Two RC channels are set to the same switch function. Give each switch a unique option.",
                "RC*_OPTION"),

            // ---- outputs ----
            R(@"servo\d*_function|no (aileron|elevator|rudder|throttle)|servo.*function|motors?:",
                "Output (servo) setup",
                "An output function is missing or set twice. Check SERVOn_FUNCTION matches your wiring (aileron, elevator, rudder, throttle).",
                "SERVO*_FUNCTION", "SERVO*_REVERSED"),

            // ---- safety, logging, misc ----
            R(@"safety switch|hardware safety",
                "Safety switch",
                "The hardware safety switch hasn't been pressed. Press and hold it until it goes solid, or turn off the safety switch requirement if your plane has none fitted.",
                "BRD_SAFETY_DEFLT", "BRD_SAFETYENABLE", "BRD_SAFETYOPTION"),
            R(@"logging|no sd card|sd card|log.*(fail|not started)",
                "Logging / SD card",
                "Logging can't start. Check the SD card is inserted, formatted FAT32, and not full or failing.",
                "LOG_BACKEND_TYPE", "LOG_DISARMED"),
            R(@"fence",
                "Geofence",
                "The geofence check failed. Check the fence settings, or wait for a GPS fix if the fence needs one.",
                "FENCE_*"),
            W(@"internal errors?",
                "Internal error",
                "The firmware reported an internal error. Reboot the flight controller; if it returns, note the error code and check the ArduPilot forum or update firmware."),
            W(@"mode not armable|not armable in|can't arm in|in this mode",
                "Flight mode",
                "Arming isn't allowed in the current flight mode. Switch to MANUAL, FBWA or another armable mode.",
                "FLTMODE*", "FLTMODE_CH", "INITIAL_MODE"),
            R(@"\bq_|vtol|quadplane",
                "QuadPlane / VTOL setup",
                "A VTOL check failed. Check the QuadPlane settings named in the message and the VTOL motor outputs.",
                "Q_*"),
        };

        static readonly Regex ParamLike = new Regex(@"\b[A-Z][A-Z0-9]*_[A-Z0-9_]{2,}\b", RegexOptions.CultureInvariant);

        /// <summary>
        /// Remove the "PreArm: " / "Arm: " prefix ArduPilot adds.
        /// </summary>
        public static string Clean(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return "";
            var m = message.Trim();
            foreach (var prefix in new[] { "PreArm:", "Arm:", "PreArm" })
            {
                if (m.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    m = m.Substring(prefix.Length).Trim();
                    break;
                }
            }
            return m;
        }

        public static bool IsPreArm(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;
            var m = message.TrimStart();
            return m.StartsWith("PreArm", StringComparison.OrdinalIgnoreCase) ||
                   m.StartsWith("Arm:", StringComparison.OrdinalIgnoreCase);
        }

        public static PreArmSuggestion Suggest(string message)
        {
            var body = Clean(message);

            // any parameter names quoted in the message itself are always relevant
            var named = ParamLike.Matches(body).Cast<Match>().Select(a => a.Value).ToList();

            foreach (var rule in Rules)
            {
                if (!rule.Pattern.IsMatch(body))
                    continue;

                return new PreArmSuggestion
                {
                    Message = body,
                    Title = rule.Title,
                    Advice = rule.Advice,
                    Params = named.Concat(rule.Params).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    IsKnown = true,
                    Actionable = rule.Actionable
                };
            }

            return new PreArmSuggestion
            {
                Message = body,
                Title = "Unrecognised check",
                Advice = named.Count > 0
                    ? "MicroPlanner doesn't have a suggestion for this one yet. Start with the parameters named in the message, and search the ArduPilot docs or forum for the exact text."
                    : "MicroPlanner doesn't have a suggestion for this one yet. Search the ArduPilot docs or forum for the exact text of the message.",
                Params = named,
                IsKnown = false
            };
        }

        /// <summary>
        /// The related parameters the user can actually change on this vehicle. Empty means "no suggestion":
        /// the failure needs waiting or a physical fix, or none of its parameters exist (or aren't loaded yet).
        /// </summary>
        public static List<string> ChangeableParams(PreArmSuggestion suggestion, IEnumerable<string> available)
        {
            var avail = available?.ToList();
            if (suggestion == null || !suggestion.Actionable || avail == null || avail.Count == 0)
                return new List<string>();
            return ResolveParams(suggestion.Params, avail);
        }

        /// <summary>
        /// Expand names/prefixes against the vehicle's parameter list. When no list is available, returns the patterns as-is.
        /// </summary>
        public static List<string> ResolveParams(IEnumerable<string> patterns, IEnumerable<string> available, int maxPerPattern = 12)
        {
            var result = new List<string>();
            var avail = available?.ToList();

            foreach (var p in patterns)
            {
                if (avail == null || avail.Count == 0)
                {
                    result.Add(p);
                    continue;
                }

                IEnumerable<string> matches;
                if (p.Contains("*"))
                {
                    var rx = new Regex("^" + Regex.Escape(p).Replace("\\*", "[A-Z0-9_]*") + "$",
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    matches = avail.Where(a => rx.IsMatch(a)).OrderBy(a => a, StringComparer.Ordinal).Take(maxPerPattern);
                }
                else
                {
                    matches = avail.Where(a => string.Equals(a, p, StringComparison.OrdinalIgnoreCase));
                }

                result.AddRange(matches);
            }

            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
