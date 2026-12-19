using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using MissionPlanner;
using MissionPlanner.Comms;
using Xamarin.Essentials;
using Xamarin.Forms;
using Color = Xamarin.Forms.Color;
using DeviceInfo = MissionPlanner.ArduPilot.DeviceInfo;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// MicroPlanner's home screen: connect, see why the plane won't arm, check the attitude, read messages.
    /// Built from native controls on top of Mission Planner's connection code (MainV2.comPort).
    /// </summary>
    public class FieldCheckPage : ContentPage
    {
        enum PortKind { Usb, Bluetooth, Udp, Tcp }

        class PortEntry
        {
            public string Label;
            public PortKind Kind;
            public DeviceInfo Device;
            public string Host;
            public int Port;
            public override string ToString() => Label;
        }

        /// <summary>
        /// Everything the screen needs from Mission Planner, read on a background thread so a stuck
        /// connection can never freeze the screen.
        /// </summary>
        class Snapshot
        {
            public bool Connected;
            public bool HasHeartbeat;
            public string SysId = "";
            public string Firmware = "";
            public CurrentState Cs;
            public (DateTime time, string message)[] Messages = new (DateTime, string)[0];
            public int ParamCount;
            public List<string> ParamNames; // only filled when the count changed
            public string ParamText = "";
            public bool BattMonitorOn;
        }

        static readonly Color Bg = Theme.Bg;
        static readonly Color Panel = Theme.Panel;
        static readonly Color Good = Theme.Green;
        static readonly Color Bad = Theme.Bad;
        static readonly Color Warn = Theme.Warn;
        static readonly Color Muted = Theme.Muted;
        static readonly Color TextMain = Theme.Text;
        static readonly Color TextDim = Theme.TextDim;

        const string LastPortKey = "microplanner_last_port";

        // ---- controls ----
        readonly Picker portPicker;
        readonly Button connectButton;
        readonly Label linkLabel;

        readonly Frame armFrame;
        readonly Label armLabel;
        readonly Label armSubLabel;
        readonly Button recheckButton;
        readonly Label powerHint;
        readonly StackLayout preArmList;
        readonly StackLayout messageList;

        readonly AttitudeView attitude;
        readonly Label ekfLabel;
        readonly Label vibeLabel;

        readonly StackLayout healthList;
        readonly Label gpsLabel;
        readonly Label battLabel;
        readonly Label modeLabel;

        readonly SuggestionCard card;

        // ---- state ----
        readonly List<PortEntry> ports = new List<PortEntry>();
        bool timerRunning;
        bool visible;
        bool connecting;
        Snapshot snap = new Snapshot();
        bool snapshotBusy;
        List<string> paramNames = new List<string>();
        int paramNamesCount = -1;
        volatile bool connectRunning;   // Mission Planner's doConnect hasn't returned yet
        DateTime connectRunningSince;
        string connectingLabel = "";
        string connectFailMessage;
        bool cancelRequested;
        static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
        bool connectStyledConnected;
        DateTime preArmSince = DateTime.MinValue;
        DateTime connectedAt = DateTime.MinValue;
        bool autoCheckSent;
        string lastPreArmKey = "~";
        string lastMessageKey = "";
        string lastHealthKey = "~";
        readonly DateTime createdAt = DateTime.Now;

        public FieldCheckPage()
        {
            Title = "Field Check";
            BackgroundColor = Bg;

            // ---------- top bar ----------
            var menuButton = SmallButton("☰");
            menuButton.Clicked += (s, e) => { if (MainPage.Instance != null) MainPage.Instance.IsPresented = true; };

            portPicker = new Picker { Title = "Select port", TextColor = TextMain, TitleColor = TextDim, FontSize = 16, BackgroundColor = Panel, VerticalOptions = LayoutOptions.Center };
            portPicker.SelectedIndexChanged += (s, e) =>
            {
                if (portPicker.SelectedItem is PortEntry p)
                    Preferences.Set(LastPortKey, p.Label);
            };

            var refreshButton = SmallButton("⟳");
            refreshButton.Clicked += async (s, e) => await RefreshPorts();

            connectButton = new Button { Text = "Connect", FontSize = 16, FontAttributes = FontAttributes.Bold, HeightRequest = 48, WidthRequest = 120, CornerRadius = 8, BackgroundColor = Good, TextColor = Color.White, VerticalOptions = LayoutOptions.Center };
            Theme.Primary(connectButton);
            connectButton.Clicked += async (s, e) => await ConnectOrDisconnect();

            linkLabel = new Label { FontSize = 14, TextColor = TextDim, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };

            var rebootButton = new Button { Text = "Reboot", FontSize = 14, HeightRequest = 48, CornerRadius = 8, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(10, 0) };
            Theme.Solid(rebootButton, Theme.Control, Theme.Text);
            rebootButton.Clicked += async (s, e) => await RebootClicked();

            var vitalsButton = new Button { Text = "Vitals", FontSize = 14, HeightRequest = 48, CornerRadius = 8, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(10, 0) };
            Theme.Primary(vitalsButton);
            vitalsButton.Clicked += (s, e) => MainPage.Instance?.ShowVitals();

            var paramsButton = new Button { Text = "Params", FontSize = 14, HeightRequest = 48, CornerRadius = 8, BackgroundColor = Theme.Green, TextColor = Color.White, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(12, 0) };
            Theme.Primary(paramsButton);
            paramsButton.Clicked += (s, e) => MainPage.Instance?.ShowParameters();

            var mpButton = new Button { Text = "Full MP", FontSize = 14, HeightRequest = 48, CornerRadius = 8, BackgroundColor = Panel, TextColor = TextMain, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(12, 0) };
            mpButton.Clicked += (s, e) => MainPage.Instance?.ShowMissionPlanner();

            var topBar = new Grid { Padding = new Thickness(6, 4), ColumnSpacing = 6, BackgroundColor = Panel };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.Children.Add(menuButton, 0, 0);
            topBar.Children.Add(portPicker, 1, 0);
            topBar.Children.Add(refreshButton, 2, 0);
            topBar.Children.Add(connectButton, 3, 0);
            topBar.Children.Add(rebootButton, 4, 0);
            topBar.Children.Add(linkLabel, 5, 0);
            topBar.Children.Add(vitalsButton, 6, 0);
            topBar.Children.Add(paramsButton, 7, 0);
            topBar.Children.Add(mpButton, 8, 0);

            // ---------- left column: arming + prearm + messages ----------
            armLabel = new Label { Text = "Not connected", FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = Color.White };
            armSubLabel = new Label { Text = "Plug in the flight controller, pick it above and press Connect.", FontSize = 14, TextColor = Color.FromHex("#E0E0E0") };
            var recheck = recheckButton = new Button { Text = "Re-check", FontSize = 14, HeightRequest = 44, CornerRadius = 8, BackgroundColor = Color.FromHex("#33000000"), TextColor = Color.White, Padding = new Thickness(12, 0), VerticalOptions = LayoutOptions.Center };
            recheck.Clicked += (s, e) => RunPreArmChecks(true);

            var armGrid = new Grid { ColumnSpacing = 8 };
            armGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            armGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            armGrid.Children.Add(new StackLayout { Spacing = 0, Children = { armLabel, armSubLabel } }, 0, 0);
            armGrid.Children.Add(recheck, 1, 0);

            armFrame = new Frame { BackgroundColor = Muted, CornerRadius = 10, Padding = new Thickness(12, 8), HasShadow = false, Content = armGrid };

            powerHint = new Label
            {
                Text = "⚡ No flight battery detected. On USB power alone, servos, GPS, compass and airspeed may be unpowered and fail checks that pass on battery.",
                FontSize = 14, TextColor = Color.Black, BackgroundColor = Theme.Warn, Padding = new Thickness(10, 6), IsVisible = false
            };

            preArmList = new StackLayout { Spacing = 6 };
            messageList = new StackLayout { Spacing = 2 };

            var left = new StackLayout
            {
                Spacing = 8,
                Padding = new Thickness(4, 8, 8, 220),
                Children =
                {
                    armFrame,
                    powerHint,
                    SectionHeader("Why it won't arm"),
                    preArmList,
                    SectionHeader("Messages"),
                    messageList
                }
            };

            // ---------- middle column: attitude ----------
            attitude = new AttitudeView { HeightRequest = 240, VerticalOptions = LayoutOptions.Start };
            ekfLabel = InfoLabel();
            vibeLabel = InfoLabel();

            var middle = new StackLayout
            {
                Spacing = 6,
                Padding = new Thickness(8, 8, 4, 220),
                Children =
                {
                    new Frame { Padding = 0, CornerRadius = 10, IsClippedToBounds = true, HasShadow = false, BackgroundColor = Color.Black, Content = attitude },
                    new Label { Text = "Tilt the plane: the horizon should follow. Wrong direction = check board orientation.", FontSize = 13, TextColor = TextDim },
                    ekfLabel,
                    vibeLabel
                }
            };

            // ---------- right column: health ----------
            modeLabel = InfoLabel();
            gpsLabel = InfoLabel();
            battLabel = InfoLabel();
            healthList = new StackLayout { Spacing = 4 };

            var right = new StackLayout
            {
                Spacing = 6,
                Padding = new Thickness(4, 8, 4, 220),
                Children =
                {
                    SectionHeader("Sensors"),
                    healthList,
                    SectionHeader("Status"),
                    modeLabel,
                    gpsLabel,
                    battLabel
                }
            };

            var columns = new Grid { ColumnSpacing = 0 };
            // attitude on the left, sensors in the middle, arming status and PreArm failures on the right
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.32, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.26, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.42, GridUnitType.Star) });
            columns.Children.Add(new ScrollView { Content = middle }, 0, 0);
            columns.Children.Add(new ScrollView { Content = right }, 1, 0);
            columns.Children.Add(new ScrollView { Content = left }, 2, 0);

            card = new SuggestionCard();

            var root = new Grid { RowSpacing = 0 };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Star });
            root.Children.Add(topBar, 0, 0);
            root.Children.Add(columns, 0, 1);
            root.Children.Add(card, 0, 1); // added last so it floats over the columns

            Content = root;

            UpdateDisconnectedState();
        }

        // ================= lifecycle =================

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            visible = true;

            try
            {
                if (Test.UsbDevices != null)
                {
                    Test.UsbDevices.USBEvent -= OnUsbEvent;
                    Test.UsbDevices.USBEvent += OnUsbEvent;
                }
            }
            catch
            {
            }

            NativeDialogs.ScreenAppeared();
            card.Refresh();
            StartTimer();
            await RefreshPorts();
        }

        protected override void OnDisappearing()
        {
            visible = false;
            NativeDialogs.ScreenDisappeared();
            try
            {
                if (Test.UsbDevices != null)
                    Test.UsbDevices.USBEvent -= OnUsbEvent;
            }
            catch
            {
            }
            base.OnDisappearing();
        }

        void OnUsbEvent(object sender, DeviceInfo e)
        {
            // a board was plugged in or removed: refresh the list, never auto-connect
            Device.BeginInvokeOnMainThread(async () => await RefreshPorts());
        }

        void StartTimer()
        {
            if (timerRunning)
                return;
            timerRunning = true;
            Device.StartTimer(TimeSpan.FromMilliseconds(250), () =>
            {
                if (!visible)
                {
                    timerRunning = false;
                    return false;
                }

                RequestSnapshot();

                try
                {
                    Tick();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("FieldCheck tick: " + ex);
                }

                return true;
            });
        }

        // ================= ports & connection =================

        async Task RefreshPorts()
        {
            var previous = (portPicker.SelectedItem as PortEntry)?.Label ?? Preferences.Get(LastPortKey, "");
            var list = new List<PortEntry>();

            try
            {
                if (Test.UsbDevices != null)
                {
                    var usb = await Test.UsbDevices.GetDeviceInfoList();
                    foreach (var d in usb ?? new List<DeviceInfo>())
                        list.Add(new PortEntry { Label = "USB: " + (string.IsNullOrEmpty(d.board) ? d.name : d.board), Kind = PortKind.Usb, Device = d });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("FieldCheck usb list: " + ex);
            }

            try
            {
                if (Test.BlueToothDevice != null)
                {
                    var bt = await Test.BlueToothDevice.GetDeviceInfoList();
                    foreach (var d in bt ?? new List<DeviceInfo>())
                        list.Add(new PortEntry { Label = "Bluetooth: " + (string.IsNullOrEmpty(d.name) ? d.board : d.name), Kind = PortKind.Bluetooth, Device = d });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("FieldCheck bt list: " + ex);
            }

            list.Add(new PortEntry { Label = "Wi-Fi: UDP 14550", Kind = PortKind.Udp, Port = 14550 });
            list.Add(new PortEntry { Label = "Wi-Fi: TCP 192.168.4.1:5760", Kind = PortKind.Tcp, Host = "192.168.4.1", Port = 5760 });

            ports.Clear();
            ports.AddRange(list);

            portPicker.ItemsSource = null;
            portPicker.ItemsSource = ports;

            // prefer a plugged-in flight controller, then the last port used
            var pick = ports.FirstOrDefault(p => p.Kind == PortKind.Usb)
                       ?? ports.FirstOrDefault(p => p.Label == previous)
                       ?? ports.FirstOrDefault();
            if (previous != "" && ports.Any(p => p.Label == previous) && ports.First(p => p.Label == previous).Kind == PortKind.Usb)
                pick = ports.First(p => p.Label == previous);

            portPicker.SelectedItem = pick;
        }

        bool IsConnected() => snap.Connected;

        void RequestSnapshot()
        {
            if (snapshotBusy)
                return; // the last read is still stuck inside Mission Planner; keep showing what we have
            snapshotBusy = true;
            var known = paramNamesCount;
            Task.Run(() => TakeSnapshot(known)).ContinueWith(t =>
            {
                Device.BeginInvokeOnMainThread(() =>
                {
                    snapshotBusy = false;
                    if (t.Status != TaskStatus.RanToCompletion || t.Result == null)
                        return;
                    snap = t.Result;
                    if (snap.ParamNames != null)
                    {
                        paramNames = snap.ParamNames;
                        paramNamesCount = snap.ParamCount;
                    }
                    else if (!snap.Connected)
                    {
                        paramNames = new List<string>();
                        paramNamesCount = -1;
                    }
                });
            });
        }

        static Snapshot TakeSnapshot(int knownParamCount)
        {
            var s = new Snapshot();
            try
            {
                var port = MainV2.comPort;
                s.Connected = port?.BaseStream != null && port.BaseStream.IsOpen;
                if (!s.Connected)
                    return s;

                var mav = port.MAV;
                s.Cs = mav.cs;
                s.HasHeartbeat = mav.sysid != 0;
                s.SysId = mav.sysid.ToString();
                try { s.Firmware = mav.cs.firmware.ToString(); } catch { }
                try { s.Messages = mav.cs.messages.ToArray(); } catch { }

                var param = mav.param;
                s.ParamCount = param.Count;
                if (param.TotalReported > 0 && param.TotalReceived < param.TotalReported)
                    s.ParamText = $" · params {param.TotalReceived}/{param.TotalReported}";
                if (s.ParamCount != knownParamCount)
                    s.ParamNames = param.Keys.ToList();
                s.BattMonitorOn = param.ContainsKey("BATT_MONITOR") && (float)param["BATT_MONITOR"] != 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FieldCheck snapshot: " + ex.Message);
            }
            return s;
        }

        static async Task<ICommsSerial> WithTimeout(Task<ICommsSerial> task, int ms)
        {
            var done = await Task.WhenAny(task, Task.Delay(ms));
            return done == task ? task.Result : null;
        }

        /// <summary>
        /// Stop a connect attempt that's waiting for an answer. Closing the port makes Mission Planner's connect give up.
        /// </summary>
        void CancelConnect(string message)
        {
            cancelRequested = true;
            connectFailMessage = message;
            NativeDialogs.QuietConnectErrors();
            Task.Run(() =>
            {
                try
                {
                    MainV2.comPort.BaseStream?.Close();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("FieldCheck cancel: " + ex.Message);
                }
            });
        }

        async Task ConnectOrDisconnect()
        {
            if (connecting)
                return;

            if (!WinForms.MissionPlannerReady)
            {
                await DisplayAlert("Starting", "Mission Planner is still starting in the background. Try again in a few seconds.", "OK");
                return;
            }

            if (connectRunning && !snap.HasHeartbeat)
            {
                CancelConnect("Connect cancelled.");
                return;
            }

            if (IsConnected())
            {
                // still downloading parameters inside Mission Planner's connect: close the port so it stops now
                if (connectRunning)
                {
                    NativeDialogs.QuietConnectErrors();
                    var _ = Task.Run(() =>
                    {
                        try { MainV2.comPort.BaseStream?.Close(); } catch { }
                    });
                }

                var mp = MainV2.instance;
                mp.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        mp.doDisconnect(MainV2.comPort);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("FieldCheck disconnect: " + ex);
                    }
                }));
                connectedAt = DateTime.MinValue;
                SuggestionCard.Dismiss();
                return;
            }

            var entry = portPicker.SelectedItem as PortEntry;
            if (entry == null)
            {
                await DisplayAlert("No port", "Pick a port first. Plug in the flight controller, then press ⟳ if it isn't listed.", "OK");
                return;
            }

            connecting = true;
            connectButton.Text = "Connecting…";
            connectButton.IsEnabled = false;

            try
            {
                ICommsSerial stream = null;
                switch (entry.Kind)
                {
                    case PortKind.Usb:
                        stream = await WithTimeout(Test.UsbDevices.GetUSB(entry.Device), 6000);
                        break;
                    case PortKind.Bluetooth:
                        stream = await WithTimeout(Test.BlueToothDevice.GetBT(entry.Device), 10000);
                        break;
                    case PortKind.Udp:
                        // listen for the flight controller's broadcast; created already open so there's no port prompt
                        stream = new UdpSerial(new UdpClient(entry.Port)) { Port = entry.Port.ToString() };
                        break;
                    case PortKind.Tcp:
                        // Host set up front so TcpSerial doesn't prompt for it
                        // autoReconnect off: its retries block whoever asks whether the port is open
                        stream = new TcpSerial { Host = entry.Host, Port = entry.Port.ToString(), autoReconnect = false };
                        break;
                }

                if (stream == null)
                {
                    await DisplayAlert("Couldn't open port", entry.Label + " didn't respond. If it's USB, unplug and replug the flight controller and allow access if Android asks.", "OK");
                    return;
                }

                MainV2.comPort.BaseStream = stream;

                var mp = MainV2.instance;
                preArmSince = DateTime.Now;
                autoCheckSent = false;
                connectedAt = DateTime.Now;
                lastPreArmKey = "~";
                connectRunning = true;
                connectRunningSince = DateTime.Now;
                connectingLabel = entry.Label;
                connectFailMessage = null;
                cancelRequested = false;

                // Mission Planner's connect must run on its own UI thread. showui:false keeps its desktop dialogs out of the way.
                mp.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        mp.doConnect(MainV2.comPort, "preset", "0", true, false);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("FieldCheck connect: " + ex);
                    }
                    finally
                    {
                        connectRunning = false;
                    }
                }));
            }
            catch (Exception ex)
            {
                await DisplayAlert("Connect failed", ex.Message, "OK");
            }
            finally
            {
                connecting = false;
                connectButton.IsEnabled = true;
            }
        }

        async Task RebootClicked()
        {
            if (!IsConnected())
            {
                await DisplayAlert("Not connected", "Connect to the flight controller first.", "OK");
                return;
            }

            if (await RebootFlightController(this))
            {
                linkLabel.Text = "Rebooting… reconnect in about 10 seconds";
                SuggestionCard.Dismiss();
                await Task.Delay(8000);
                await RefreshPorts();
            }
        }

        /// <summary>
        /// Confirm, then reboot the flight controller and disconnect cleanly. Refuses while armed.
        /// Returns true if the reboot was sent.
        /// </summary>
        public static async Task<bool> RebootFlightController(Page page, bool confirm = true)
        {
            bool armed = false;
            try { armed = MainV2.comPort.MAV.cs.armed; } catch { }

            if (armed)
            {
                await page.DisplayAlert("Plane is armed", "Disarm before rebooting the flight controller.", "OK");
                return false;
            }

            var ok = !confirm || await page.DisplayAlert("Reboot flight controller?",
                "The flight controller restarts and the connection drops. Reconnect after about 10 seconds.",
                "Reboot", "Cancel");
            if (!ok)
                return false;

            await Task.Run(() =>
            {
                try
                {
                    MainV2.comPort.doReboot(false, true);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Reboot: " + ex);
                }
            });

            // the link is gone once the board restarts: close it so Connect works again
            try
            {
                var mp = MainV2.instance;
                mp?.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        mp.doDisconnect(MainV2.comPort);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("Disconnect after reboot: " + ex);
                    }
                }));
            }
            catch
            {
            }

            return true;
        }

        void RunPreArmChecks(bool userRequested)
        {
            if (!IsConnected())
                return;

            if (userRequested)
            {
                preArmSince = DateTime.Now;
                lastPreArmKey = "~";
                preArmList.Children.Clear();
                preArmList.Children.Add(DimText("Checking…"));
            }

            Task.Run(() =>
            {
                try
                {
                    MainV2.comPort.doCommand(MAVLink.MAV_CMD.RUN_PREARM_CHECKS, 0, 0, 0, 0, 0, 0, 0, false);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("FieldCheck prearm: " + ex);
                }
            });
        }

        // ================= periodic update =================

        void Tick()
        {
            var connected = snap.Connected;
            var waiting = connectRunning && !snap.HasHeartbeat; // connect started, nothing has answered yet

            // give up on a port that never answers
            if (waiting && !cancelRequested && DateTime.Now - connectRunningSince > ConnectTimeout)
                CancelConnect($"No flight controller answered on {connectingLabel}. Check it's plugged in and powered, or pick another port.");

            connectButton.Text = connecting ? "Opening…" : waiting ? (cancelRequested ? "Stopping…" : "Cancel") : connected ? "Disconnect" : "Connect";
            var red = connected || waiting;
            if (red != connectStyledConnected)
            {
                // red Cancel/Disconnect while a link is up or being tried, Mission Planner green Connect otherwise
                connectStyledConnected = red;
                if (red)
                    Theme.Solid(connectButton, Bad, Color.White);
                else
                    Theme.Primary(connectButton);
            }
            portPicker.IsEnabled = !connected && !connecting && !waiting;
            var linkUp = connected && snap.HasHeartbeat;
            recheckButton.IsEnabled = linkUp;
            recheckButton.Opacity = linkUp ? 1 : 0.4;

            if (waiting)
            {
                var secs = (int)(DateTime.Now - connectRunningSince).TotalSeconds;
                linkLabel.Text = $"Connecting to {connectingLabel}… {secs}s";
                SetArm(Muted, "Connecting…", cancelRequested ? "Stopping…" : $"Waiting for an answer from {connectingLabel}. Press Cancel to stop.");
                return;
            }

            if (!connected || snap.Cs == null)
            {
                UpdateDisconnectedState();
                return;
            }

            var cs = snap.Cs;
            var hasHeartbeat = snap.HasHeartbeat;

            linkLabel.Text = hasHeartbeat
                ? $"Connected · {snap.Firmware} · sysid {snap.SysId}{snap.ParamText}"
                : "Waiting for heartbeat…";

            // ask the autopilot to re-send its PreArm failures once the link is up
            if (hasHeartbeat && !autoCheckSent && DateTime.Now - connectedAt > TimeSpan.FromSeconds(4))
            {
                autoCheckSent = true;
                RunPreArmChecks(false);
            }

            var preArm = CurrentPreArmFailures(cs);
            UpdateArmStatus(cs, preArm, hasHeartbeat);
            UpdatePreArmList(preArm);
            UpdateMessages(cs);

            attitude.Update(cs.roll, cs.pitch, cs.yaw, hasHeartbeat);
            UpdateEkfAndVibe(cs);
            UpdateHealth(cs);
            UpdateStatus(cs);
        }

        List<string> CurrentPreArmFailures(CurrentState cs)
        {
            var msgs = snap.Messages;

            // ArduPilot repeats PreArm failures about every 30 s while disarmed; drop ones not seen for a while
            var cutoff = DateTime.Now.AddSeconds(-65);
            var since = preArmSince > cutoff ? preArmSince.AddSeconds(-1) : cutoff;

            return msgs
                .Where(m => m.time >= since && PreArmSuggestions.IsPreArm(m.message))
                .Select(m => PreArmSuggestions.Clean(m.message))
                .Where(m => m.Length > 0)
                .Distinct()
                .ToList();
        }

        void UpdateArmStatus(CurrentState cs, List<string> preArm, bool hasHeartbeat)
        {
            if (!hasHeartbeat)
            {
                SetArm(Muted, "Connecting…", "Waiting for the flight controller to respond.");
                return;
            }

            if (cs.armed)
            {
                SetArm(Warn, "ARMED", "The plane is armed. Disarm before working on it.");
                return;
            }

            // ArduPilot 4.1+ reports overall PreArm state in SYS_STATUS
            var supportsFlag = cs.sensors_enabled.seen && cs.sensors_enabled.prearm;

            if (supportsFlag)
            {
                if (cs.sensors_health.prearm)
                    SetArm(Good, "Ready to arm", "All PreArm checks pass.");
                else
                    SetArm(Bad, "Not ready to arm", preArm.Count > 0
                        ? $"{preArm.Count} check{(preArm.Count == 1 ? "" : "s")} failing. Tap one for a suggestion."
                        : "Waiting for the failure details… press Re-check.");
                return;
            }

            if (preArm.Count > 0)
                SetArm(Bad, "Not ready to arm", $"{preArm.Count} check{(preArm.Count == 1 ? "" : "s")} failing. Tap one for a suggestion.");
            else
                SetArm(Muted, "No failures reported", "This firmware doesn't report overall arming state; no PreArm messages in the last minute.");
        }

        void SetArm(Color color, string title, string sub)
        {
            if (armFrame.BackgroundColor != color)
                armFrame.BackgroundColor = color;
            if (armLabel.Text != title)
                armLabel.Text = title;
            if (armSubLabel.Text != sub)
                armSubLabel.Text = sub;
        }

        List<string> VehicleParamNames() => paramNames;

        void UpdatePreArmList(List<string> preArm)
        {
            var available = VehicleParamNames();
            // include the parameter count so rows gain their suggestions once parameters finish loading
            var key = available.Count + "\n" + string.Join("\n", preArm);
            if (key == lastPreArmKey)
                return;
            lastPreArmKey = key;

            preArmList.Children.Clear();

            if (preArm.Count == 0)
            {
                preArmList.Children.Add(DimText(DateTime.Now - preArmSince < TimeSpan.FromSeconds(8) ? "Checking…" : "No PreArm failures reported."));
                return;
            }

            foreach (var msg in preArm)
            {
                var suggestion = PreArmSuggestions.Suggest(msg);
                // only offer a suggestion when there's a parameter on this plane that can be changed
                var changeable = PreArmSuggestions.ChangeableParams(suggestion, available).Count > 0;

                var text = new Label { Text = msg, FontSize = 17, TextColor = Color.White, FontAttributes = FontAttributes.Bold };
                var content = new StackLayout { Spacing = 2, Children = { text } };
                if (changeable)
                    content.Children.Add(new Label { Text = "💡 " + suggestion.Title + " · tap for a suggestion", FontSize = 13, TextColor = Color.FromHex("#FFCDD2") });

                var row = new Frame
                {
                    BackgroundColor = Theme.BadRow,
                    BorderColor = changeable ? Theme.GreenLight : Bad,
                    CornerRadius = 8,
                    Padding = new Thickness(10, 8),
                    HasShadow = false,
                    Content = content
                };

                if (changeable)
                {
                    var tap = new TapGestureRecognizer();
                    tap.Tapped += (s, e) => SuggestionCard.Show(suggestion);
                    row.GestureRecognizers.Add(tap);
                }

                preArmList.Children.Add(row);
            }
        }

        void UpdateMessages(CurrentState cs)
        {
            var msgs = snap.Messages;

            var recent = msgs.Reverse().Take(40).ToArray();
            var key = recent.Length + "|" + (recent.Length > 0 ? recent[0].time.Ticks + recent[0].message : "");
            if (key == lastMessageKey)
                return;
            lastMessageKey = key;

            messageList.Children.Clear();
            if (recent.Length == 0)
            {
                messageList.Children.Add(DimText("No messages yet."));
                return;
            }

            foreach (var m in recent)
            {
                var isPreArm = PreArmSuggestions.IsPreArm(m.message);
                messageList.Children.Add(new Label
                {
                    Text = m.time.ToString("HH:mm:ss") + "  " + m.message,
                    FontSize = 14,
                    TextColor = isPreArm ? Theme.BadText : TextMain
                });
            }
        }

        void UpdateEkfAndVibe(CurrentState cs)
        {
            var ekf = cs.ekfstatus;
            string ekfText = ekf < 0.5 ? "OK" : ekf < 0.8 ? "Warning" : "BAD";
            ekfLabel.Text = $"EKF: {ekfText}  (worst variance {ekf:0.00})\nvel {cs.ekfvelv:0.00} · pos {cs.ekfposhor:0.00} · hgt {cs.ekfposvert:0.00} · mag {cs.ekfcompv:0.00}";
            ekfLabel.TextColor = ekf < 0.5 ? TextMain : ekf < 0.8 ? Warn : Theme.BadText;

            var vibe = Math.Max(cs.vibex, Math.Max(cs.vibey, cs.vibez));
            string vibeText = vibe < 30 ? "OK" : vibe < 60 ? "High" : "Too high";
            vibeLabel.Text = $"Vibration: {vibeText}  (x {cs.vibex:0} · y {cs.vibey:0} · z {cs.vibez:0} m/s²)";
            vibeLabel.TextColor = vibe < 30 ? TextMain : vibe < 60 ? Warn : Theme.BadText;
        }

        static readonly (string name, Func<CurrentState.Mavlink_Sensors, bool> read)[] Sensors =
        {
            ("Gyro", s => s.gyro),
            ("Accelerometer", s => s.accelerometer),
            ("Compass", s => s.compass),
            ("Barometer", s => s.barometer),
            ("Airspeed", s => s.differential_pressure),
            ("GPS", s => s.gps),
            ("RC receiver", s => s.rc_receiver),
            ("AHRS", s => s.ahrs),
            ("Battery", s => s.battery),
            ("Logging", s => s.logging),
        };

        void UpdateHealth(CurrentState cs)
        {
            var rows = new List<(string name, string state, Color color)>();

            if (!cs.sensors_present.seen)
            {
                rows.Add(("Waiting for sensor report…", "", TextDim));
            }
            else
            {
                foreach (var (name, read) in Sensors)
                {
                    bool present, enabled, healthy;
                    try
                    {
                        present = read(cs.sensors_present);
                        enabled = read(cs.sensors_enabled);
                        healthy = read(cs.sensors_health);
                    }
                    catch
                    {
                        continue;
                    }

                    if (!present && !enabled)
                        continue; // not fitted

                    if (!enabled)
                        rows.Add((name, "off", Muted));
                    else if (healthy)
                        rows.Add((name, "OK", Good));
                    else
                        rows.Add((name, "FAIL", Bad));
                }
            }

            var key = string.Join("|", rows.Select(r => r.name + r.state));
            if (key == lastHealthKey)
                return;
            lastHealthKey = key;

            healthList.Children.Clear();
            foreach (var (name, state, color) in rows)
            {
                var grid = new Grid { ColumnSpacing = 6 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = 64 });
                grid.Children.Add(new Label { Text = name, FontSize = 16, TextColor = TextMain, VerticalOptions = LayoutOptions.Center }, 0, 0);
                if (state != "")
                {
                    grid.Children.Add(new Frame
                    {
                        BackgroundColor = color,
                        CornerRadius = 6,
                        Padding = new Thickness(4, 2),
                        HasShadow = false,
                        Content = new Label { Text = state, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Color.White, HorizontalTextAlignment = TextAlignment.Center }
                    }, 1, 0);
                }
                healthList.Children.Add(grid);
            }
        }

        void UpdateStatus(CurrentState cs)
        {
            modeLabel.Text = "Mode: " + (string.IsNullOrEmpty(cs.mode) ? "—" : cs.mode);

            string fix;
            switch ((int)cs.gpsstatus)
            {
                case 0: fix = "no GPS"; break;
                case 1: fix = "no fix"; break;
                case 2: fix = "2D fix"; break;
                case 3: fix = "3D fix"; break;
                case 4: fix = "3D DGPS"; break;
                case 5: fix = "RTK float"; break;
                case 6: fix = "RTK fixed"; break;
                default: fix = "fix " + cs.gpsstatus; break;
            }
            gpsLabel.Text = $"GPS: {fix} · {cs.satcount:0} sats · HDOP {cs.gpshdop:0.0}";
            gpsLabel.TextColor = cs.gpsstatus >= 3 ? TextMain : Warn;

            bool monitorOn = snap.BattMonitorOn;

            if (!monitorOn)
            {
                battLabel.Text = "Battery: monitor off or not loaded yet";
                battLabel.TextColor = TextDim;
                powerHint.IsVisible = false;
            }
            else
            {
                battLabel.Text = $"Battery: {cs.battery_voltage:0.00} V";
                battLabel.TextColor = TextMain;
                powerHint.IsVisible = cs.battery_voltage < 5.0;
            }
        }

        void UpdateDisconnectedState()
        {
            if (WinForms.MissionPlannerReady)
                linkLabel.Text = "Not connected";
            else if (DateTime.Now - createdAt < TimeSpan.FromSeconds(25))
                linkLabel.Text = "Starting Mission Planner…";
            else
                linkLabel.Text = "Still starting. Open Full MP in case it's waiting on a prompt.";
            if (!string.IsNullOrEmpty(connectFailMessage))
                SetArm(Warn, "Couldn't connect", connectFailMessage);
            else
                SetArm(Muted, "Not connected", "Plug in the flight controller, pick it above and press Connect.");
            powerHint.IsVisible = false;

            if (lastPreArmKey != "")
            {
                lastPreArmKey = "";
                preArmList.Children.Clear();
                preArmList.Children.Add(DimText("Connect to see arming checks."));
            }

            if (lastHealthKey != "")
            {
                lastHealthKey = "";
                healthList.Children.Clear();
                healthList.Children.Add(DimText("Connect to see sensor health."));
            }

            attitude.Update(0, 0, 0, false);
            ekfLabel.Text = "";
            vibeLabel.Text = "";
            modeLabel.Text = "";
            gpsLabel.Text = "";
            battLabel.Text = "";
        }

        // ================= helpers =================

        static Button SmallButton(string text)
        {
            return new Button { Text = text, FontSize = 20, WidthRequest = 48, HeightRequest = 48, Padding = 0, CornerRadius = 8, BackgroundColor = Theme.Control, TextColor = Color.White, VerticalOptions = LayoutOptions.Center };
        }

        static Label SectionHeader(string text)
        {
            return new Label { Text = text.ToUpperInvariant(), FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = TextDim, Margin = new Thickness(0, 6, 0, 0) };
        }

        static Label InfoLabel()
        {
            return new Label { FontSize = 15, TextColor = TextMain };
        }

        static Label DimText(string text)
        {
            return new Label { Text = text, FontSize = 15, TextColor = TextDim };
        }
    }
}
