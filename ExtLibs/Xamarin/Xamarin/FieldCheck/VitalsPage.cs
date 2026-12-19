using System;
using System.Collections.Generic;
using System.Linq;
using MissionPlanner;
using Xamarin.Forms;
using Color = Xamarin.Forms.Color;
using Rectangle = Xamarin.Forms.Rectangle;
// not "using MissionPlanner.Utilities / .ArduPilot": their Device, Grid and Frame types clash with Xamarin.Forms
using ParameterMetaDataRepository = MissionPlanner.Utilities.ParameterMetaDataRepository;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// "Check all vitals": live RC inputs (by role), the mode the switch selects, and servo outputs (by function).
    /// Wiggle the sticks and flip switches to check the receiver; tilt the plane in FBWA to check surface directions.
    /// </summary>
    public class VitalsPage : ContentPage
    {
        class BarRow
        {
            public int Channel;
            public Label Name;
            public Label Value;
            public BoxView Fill;
            public BoxView Centre;
            public View View;
        }

        static readonly Func<CurrentState, float>[] RcIn =
        {
            c => c.ch1in, c => c.ch2in, c => c.ch3in, c => c.ch4in, c => c.ch5in, c => c.ch6in, c => c.ch7in, c => c.ch8in,
            c => c.ch9in, c => c.ch10in, c => c.ch11in, c => c.ch12in, c => c.ch13in, c => c.ch14in, c => c.ch15in, c => c.ch16in
        };

        static readonly Func<CurrentState, float>[] ServoOut =
        {
            c => c.ch1out, c => c.ch2out, c => c.ch3out, c => c.ch4out, c => c.ch5out, c => c.ch6out, c => c.ch7out, c => c.ch8out,
            c => c.ch9out, c => c.ch10out, c => c.ch11out, c => c.ch12out, c => c.ch13out, c => c.ch14out, c => c.ch15out, c => c.ch16out
        };

        // ArduPilot's PWM bands for the six flight mode switch positions
        static int ModeSlot(float pwm)
        {
            if (pwm <= 1230) return 1;
            if (pwm <= 1360) return 2;
            if (pwm <= 1490) return 3;
            if (pwm <= 1620) return 4;
            if (pwm <= 1749) return 5;
            return 6;
        }

        readonly StackLayout rcList;
        readonly StackLayout servoList;
        readonly Label linkLabel;
        readonly Label modeLabel;
        readonly Label rssiLabel;

        readonly List<BarRow> rcRows = new List<BarRow>();
        readonly List<BarRow> servoRows = new List<BarRow>();
        int builtForParamCount = -1;
        bool visible;
        bool timerRunning;
        int modeChannel = 8;

        public VitalsPage()
        {
            Title = "Vitals";
            BackgroundColor = Theme.Bg;

            var menuButton = new Button { Text = "☰", FontSize = 20, WidthRequest = 48, HeightRequest = 48, Padding = 0, CornerRadius = 8, TextColor = Color.White, VerticalOptions = LayoutOptions.Center };
            Theme.Solid(menuButton, Theme.Control, Theme.Text);
            menuButton.Clicked += (s, e) => { if (MainPage.Instance != null) MainPage.Instance.IsPresented = true; };

            var backButton = new Button { Text = "‹ Field Check", FontSize = 14, HeightRequest = 48, CornerRadius = 8, Padding = new Thickness(10, 0), VerticalOptions = LayoutOptions.Center };
            Theme.Solid(backButton, Theme.Control, Theme.Text);
            backButton.Clicked += (s, e) => MainPage.Instance?.ShowFieldCheck();

            linkLabel = new Label { FontSize = 14, TextColor = Theme.TextDim, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };

            var topBar = new Grid { Padding = new Thickness(6, 4), ColumnSpacing = 6, BackgroundColor = Theme.Panel };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            topBar.Children.Add(menuButton, 0, 0);
            topBar.Children.Add(backButton, 1, 0);
            topBar.Children.Add(linkLabel, 2, 0);

            modeLabel = new Label { FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text };
            rssiLabel = new Label { FontSize = 15, TextColor = Theme.TextDim };
            rcList = new StackLayout { Spacing = 4 };
            servoList = new StackLayout { Spacing = 4 };

            var left = new StackLayout
            {
                Spacing = 6,
                Padding = new Thickness(8, 8, 4, 24),
                Children =
                {
                    Header("RC inputs (move every stick and switch)"),
                    modeLabel,
                    rssiLabel,
                    rcList
                }
            };

            var right = new StackLayout
            {
                Spacing = 6,
                Padding = new Thickness(4, 8, 8, 24),
                Children =
                {
                    Header("Servo outputs (tilt in FBWA: surfaces should correct)"),
                    servoList
                }
            };

            var columns = new Grid { ColumnSpacing = 0 };
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            columns.Children.Add(new ScrollView { Content = left }, 0, 0);
            columns.Children.Add(new ScrollView { Content = right }, 1, 0);

            var root = new Grid { RowSpacing = 0 };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Star });
            root.Children.Add(topBar, 0, 0);
            root.Children.Add(columns, 0, 1);
            Content = root;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();
            visible = true;
            NativeDialogs.ScreenAppeared();
            builtForParamCount = -1;

            if (timerRunning)
                return;
            timerRunning = true;
            Device.StartTimer(TimeSpan.FromMilliseconds(150), () =>
            {
                if (!visible)
                {
                    timerRunning = false;
                    return false;
                }

                try
                {
                    Tick();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Vitals tick: " + ex);
                }

                return true;
            });
        }

        protected override void OnDisappearing()
        {
            visible = false;
            NativeDialogs.ScreenDisappeared();
            base.OnDisappearing();
        }

        static bool Connected()
        {
            try
            {
                return MainV2.comPort?.BaseStream != null && MainV2.comPort.BaseStream.IsOpen;
            }
            catch
            {
                return false;
            }
        }

        static double Param(string name, double fallback)
        {
            try
            {
                var p = MainV2.comPort.MAV.param;
                if (p.ContainsKey(name))
                    return p[name].Value;
            }
            catch
            {
            }
            return fallback;
        }

        static bool HasParam(string name)
        {
            try
            {
                return MainV2.comPort.MAV.param.ContainsKey(name);
            }
            catch
            {
                return false;
            }
        }

        void Tick()
        {
            if (!Connected())
            {
                linkLabel.Text = "Not connected";
                modeLabel.Text = "Connect on Field Check to see live inputs and outputs.";
                rssiLabel.Text = "";
                if (rcRows.Count > 0 || servoRows.Count > 0)
                {
                    rcRows.Clear();
                    servoRows.Clear();
                    rcList.Children.Clear();
                    servoList.Children.Clear();
                }
                builtForParamCount = -1;
                return;
            }

            var cs = MainV2.comPort.MAV.cs;
            linkLabel.Text = "Live · mode " + (string.IsNullOrEmpty(cs.mode) ? "—" : cs.mode) + (cs.armed ? " · ARMED" : "");

            int paramCount = 0;
            try { paramCount = MainV2.comPort.MAV.param.Count; } catch { }
            if (paramCount != builtForParamCount)
            {
                builtForParamCount = paramCount;
                BuildRows();
            }

            // receiver
            bool failsafe = cs.failsafe;
            var rssiParts = new List<string>();
            if (cs.rxrssi > 0) rssiParts.Add($"RX RSSI {cs.rxrssi}%");
            if (failsafe) rssiParts.Add("⚠ FAILSAFE");
            rssiLabel.Text = rssiParts.Count > 0 ? string.Join(" · ", rssiParts) : "";
            rssiLabel.TextColor = failsafe ? Theme.BadText : Theme.TextDim;

            // flight mode switch
            if (modeChannel >= 1 && modeChannel <= 16)
            {
                var pwm = RcIn[modeChannel - 1](cs);
                if (pwm <= 0)
                {
                    modeLabel.Text = $"Mode switch (ch{modeChannel}): no signal";
                    modeLabel.TextColor = Theme.BadText;
                }
                else
                {
                    var slot = ModeSlot(pwm);
                    var modeNum = (int)Param("FLTMODE" + slot, -1);
                    modeLabel.Text = $"Mode switch (ch{modeChannel}): position {slot} → {ModeName(cs, modeNum)}";
                    modeLabel.TextColor = Theme.Text;
                }
            }

            foreach (var row in rcRows)
                Update(row, RcIn[row.Channel - 1](cs), 800, 2200);

            foreach (var row in servoRows)
                Update(row, ServoOut[row.Channel - 1](cs), 800, 2200);
        }

        static string ModeName(CurrentState cs, int modeNum)
        {
            if (modeNum < 0)
                return "?";
            try
            {
                var modes = MissionPlanner.ArduPilot.Common.getModesList(cs.firmware);
                var m = modes.FirstOrDefault(a => a.Key == modeNum);
                if (!string.IsNullOrEmpty(m.Value))
                    return m.Value;
            }
            catch
            {
            }
            return "mode " + modeNum;
        }

        void BuildRows()
        {
            rcRows.Clear();
            servoRows.Clear();
            rcList.Children.Clear();
            servoList.Children.Clear();

            modeChannel = (int)Param("FLTMODE_CH", 8);

            // RC inputs: first 8 always, more if the receiver sends them
            var roles = new Dictionary<int, string>();
            void Role(string param, int fallback, string name)
            {
                var ch = (int)Param(param, fallback);
                if (ch >= 1 && ch <= 16)
                    roles[ch] = roles.ContainsKey(ch) ? roles[ch] + " / " + name : name;
            }
            Role("RCMAP_ROLL", 1, "Roll");
            Role("RCMAP_PITCH", 2, "Pitch");
            Role("RCMAP_THROTTLE", 3, "Throttle");
            Role("RCMAP_YAW", 4, "Yaw");
            if (modeChannel >= 1 && modeChannel <= 16)
                roles[modeChannel] = roles.ContainsKey(modeChannel) ? roles[modeChannel] + " / Mode switch" : "Mode switch";

            var cs = MainV2.comPort.MAV.cs;
            int rcCount = 8;
            for (int ch = 9; ch <= 16; ch++)
                if (RcIn[ch - 1](cs) > 0)
                    rcCount = ch;

            for (int ch = 1; ch <= rcCount; ch++)
            {
                string name;
                if (!roles.TryGetValue(ch, out name))
                {
                    // aux switch function, if set
                    var option = (int)Param($"RC{ch}_OPTION", 0);
                    name = option != 0 ? OptionName(ch, option) : "";
                }

                var row = MakeRow(ch, $"RC{ch}", name, false);
                rcRows.Add(row);
                rcList.Children.Add(row.View);
            }

            // servo outputs: only the ones with a function assigned
            var vehicle = "ArduPlane";
            try { vehicle = cs.firmware.ToString(); } catch { }

            for (int ch = 1; ch <= 16; ch++)
            {
                if (!HasParam($"SERVO{ch}_FUNCTION"))
                    continue;
                var function = (int)Param($"SERVO{ch}_FUNCTION", 0);
                if (function == 0)
                    continue;

                var name = FunctionName(ch, function, vehicle);
                if (Param($"SERVO{ch}_REVERSED", 0) != 0)
                    name += " (reversed)";

                var row = MakeRow(ch, $"OUT{ch}", name, true);
                servoRows.Add(row);
                servoList.Children.Add(row.View);
            }

            if (servoRows.Count == 0)
                servoList.Children.Add(new Label { Text = builtForParamCount > 0 ? "No servo outputs have a function set." : "Waiting for parameters…", FontSize = 15, TextColor = Theme.TextDim });
        }

        static string FunctionName(int ch, int function, string vehicle)
        {
            try
            {
                var opts = ParameterMetaDataRepository.GetParameterOptionsInt($"SERVO{ch}_FUNCTION", vehicle);
                var o = opts.FirstOrDefault(a => a.Key == function);
                if (!string.IsNullOrEmpty(o.Value))
                    return o.Value;
            }
            catch
            {
            }
            return "function " + function;
        }

        static string OptionName(int ch, int option)
        {
            var vehicle = "ArduPlane";
            try { vehicle = MainV2.comPort.MAV.cs.firmware.ToString(); } catch { }
            try
            {
                var opts = ParameterMetaDataRepository.GetParameterOptionsInt($"RC{ch}_OPTION", vehicle);
                var o = opts.FirstOrDefault(a => a.Key == option);
                if (!string.IsNullOrEmpty(o.Value))
                    return o.Value;
            }
            catch
            {
            }
            return "option " + option;
        }

        static BarRow MakeRow(int channel, string label, string role, bool output)
        {
            var name = new Label
            {
                Text = role.Length > 0 ? $"{label}  {role}" : label,
                FontSize = 15,
                TextColor = role.Length > 0 ? Theme.Text : Theme.TextDim,
                FontAttributes = role.Length > 0 ? FontAttributes.Bold : FontAttributes.None,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            var value = new Label { FontSize = 15, TextColor = Theme.Text, HorizontalTextAlignment = TextAlignment.End, WidthRequest = 56 };

            var track = new BoxView { Color = Theme.Control, CornerRadius = 4 };
            var fill = new BoxView { Color = output ? Theme.ButtonTop : Theme.Green, CornerRadius = 4 };
            var centre = new BoxView { Color = Color.FromHex("#80FFFFFF") };

            var bar = new AbsoluteLayout { HeightRequest = 18 };
            AbsoluteLayout.SetLayoutBounds(track, new Rectangle(0, 0, 1, 1));
            AbsoluteLayout.SetLayoutFlags(track, AbsoluteLayoutFlags.All);
            AbsoluteLayout.SetLayoutBounds(fill, new Rectangle(0, 0, 0, 1));
            AbsoluteLayout.SetLayoutFlags(fill, AbsoluteLayoutFlags.All);
            // 1500 µs marker
            AbsoluteLayout.SetLayoutBounds(centre, new Rectangle(0.5, 0, 2, 1));
            AbsoluteLayout.SetLayoutFlags(centre, AbsoluteLayoutFlags.PositionProportional | AbsoluteLayoutFlags.HeightProportional);
            bar.Children.Add(track);
            bar.Children.Add(fill);
            bar.Children.Add(centre);

            var top = new Grid { ColumnSpacing = 6 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Children.Add(name, 0, 0);
            top.Children.Add(value, 1, 0);

            var view = new StackLayout { Spacing = 2, Padding = new Thickness(0, 2), Children = { top, bar } };

            return new BarRow { Channel = channel, Name = name, Value = value, Fill = fill, Centre = centre, View = view };
        }

        static void Update(BarRow row, float pwm, float min, float max)
        {
            var text = pwm > 0 ? pwm.ToString("0") : "—";
            if (row.Value.Text != text)
                row.Value.Text = text;

            double p = pwm <= 0 ? 0 : Math.Max(0, Math.Min(1, (pwm - min) / (max - min)));
            var bounds = new Rectangle(0, 0, p, 1);
            if (AbsoluteLayout.GetLayoutBounds(row.Fill) != bounds)
                AbsoluteLayout.SetLayoutBounds(row.Fill, bounds);
        }

        static Label Header(string text)
        {
            return new Label { Text = text.ToUpperInvariant(), FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Theme.TextDim, Margin = new Thickness(0, 4, 0, 0) };
        }
    }
}
