using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using MissionPlanner;
// not "using MissionPlanner.Utilities": its Device and Grid types clash with Xamarin.Forms
using ParameterMetaDataConstants = MissionPlanner.Utilities.ParameterMetaDataConstants;
using ParameterMetaDataRepository = MissionPlanner.Utilities.ParameterMetaDataRepository;
using Xamarin.Essentials;
using Xamarin.Forms;
using Color = Xamarin.Forms.Color;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// One row in the parameter list.
    /// </summary>
    public class ParamItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        void Changed([CallerMemberName] string name = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public string Name { get; set; }
        public string Folder { get; set; } = "OTHER";
        public bool IsInteger { get; set; }

        double value;
        public double Value
        {
            get => value;
            set { this.value = value; Changed(); Changed(nameof(ValueText)); }
        }

        double? pending;
        public double? Pending
        {
            get => pending;
            set { pending = value; Changed(); Changed(nameof(ValueText)); Changed(nameof(RowColor)); Changed(nameof(ValueColor)); }
        }

        string displayName = "";
        public string DisplayName
        {
            get => displayName;
            set { displayName = value ?? ""; Changed(); }
        }

        bool favourite;
        public bool Favourite
        {
            get => favourite;
            set { favourite = value; Changed(); Changed(nameof(Star)); }
        }

        public string Star => favourite ? "★" : "";

        public string ValueText => Pending.HasValue
            ? ParamsPage.Format(Value, IsInteger) + " → " + ParamsPage.Format(Pending.Value, IsInteger)
            : ParamsPage.Format(Value, IsInteger);

        public Color RowColor => Pending.HasValue ? Color.FromHex("#3E2F00") : Color.Transparent;
        public Color ValueColor => Pending.HasValue ? Color.FromHex("#FFD54F") : Color.FromHex("#ECEFF1");
    }

    /// <summary>
    /// One folder row: a group of parameters sharing a prefix (ARMING, BATT, SERVO ...).
    /// </summary>
    public class FolderItem
    {
        public string Folder { get; set; }
        public string Title { get; set; }
        public int Count { get; set; }
        public int PendingCount { get; set; }

        public string CountText => PendingCount > 0 ? $"{Count} · {PendingCount} pending  ›" : $"{Count}  ›";
        public Color CountColor => PendingCount > 0 ? Color.FromHex("#FFD54F") : Color.FromHex("#90A4AE");
    }

    class ParamRowSelector : DataTemplateSelector
    {
        public DataTemplate ParamTemplate { get; set; }
        public DataTemplate FolderTemplate { get; set; }

        protected override DataTemplate OnSelectTemplate(object item, BindableObject container)
        {
            return item is FolderItem ? FolderTemplate : ParamTemplate;
        }
    }

    /// <summary>
    /// Phone-friendly parameter page: search as you type, filters, tap to edit with the right control
    /// (option list, bitmask checkboxes or number pad), changes staged until Write.
    /// </summary>
    public class ParamsPage : ContentPage
    {
        enum Filter { All, Modified, Favourites, Suggested }

        static readonly Color Bg = Color.FromHex("#101418");
        static readonly Color Panel = Color.FromHex("#1C232B");
        static readonly Color TextMain = Color.FromHex("#ECEFF1");
        static readonly Color TextDim = Color.FromHex("#90A4AE");
        static readonly Color Accent = Color.FromHex("#1565C0");
        static readonly Color Good = Color.FromHex("#2E7D32");
        static readonly Color Bad = Color.FromHex("#C62828");

        const string FavouritesKey = "microplanner_param_favourites";

        readonly Entry search;
        readonly Button writeButton;
        readonly Dictionary<Filter, Button> filterButtons = new Dictionary<Filter, Button>();
        readonly CollectionView list;
        readonly Label emptyLabel;
        readonly ContentView editorHost;
        readonly SuggestionCard card;

        readonly List<ParamItem> items = new List<ParamItem>();
        readonly Dictionary<string, ParamItem> byName = new Dictionary<string, ParamItem>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> favourites;
        Filter filter = Filter.All;
        string currentFolder;
        readonly Grid folderBar;
        readonly Label folderTitle;
        int loadedCount = -1;
        string loadedSysid = "";
        ParamItem editing;
        bool writing;
        bool visible;
        bool timerRunning;

        public ParamsPage()
        {
            Title = "Parameters";
            BackgroundColor = Bg;

            favourites = new HashSet<string>(
                (Preferences.Get(FavouritesKey, "") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase);

            // ---------- top bar ----------
            var menuButton = SmallButton("☰");
            menuButton.Clicked += (s, e) => { if (MainPage.Instance != null) MainPage.Instance.IsPresented = true; };

            var backButton = new Button { Text = "‹ Field Check", FontSize = 14, HeightRequest = 48, CornerRadius = 8, BackgroundColor = Color.FromHex("#2B3640"), TextColor = Color.White, Padding = new Thickness(10, 0), VerticalOptions = LayoutOptions.Center };
            backButton.Clicked += (s, e) => MainPage.Instance?.ShowFieldCheck();

            search = new Entry { Placeholder = "Search (e.g. ARSPD, compass, failsafe)", FontSize = 16, TextColor = TextMain, PlaceholderColor = TextDim, BackgroundColor = Panel, ClearButtonVisibility = ClearButtonVisibility.WhileEditing, VerticalOptions = LayoutOptions.Center, Keyboard = Keyboard.Create(KeyboardFlags.None) };
            search.TextChanged += (s, e) => ApplyFilter();

            writeButton = new Button { Text = "Write", FontSize = 16, FontAttributes = FontAttributes.Bold, HeightRequest = 48, WidthRequest = 120, CornerRadius = 8, BackgroundColor = Good, TextColor = Color.White, IsEnabled = false, VerticalOptions = LayoutOptions.Center };
            writeButton.Clicked += async (s, e) => await WritePending();

            var topBar = new Grid { Padding = new Thickness(6, 4), ColumnSpacing = 6, BackgroundColor = Panel };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.Children.Add(menuButton, 0, 0);
            topBar.Children.Add(backButton, 1, 0);
            topBar.Children.Add(search, 2, 0);
            topBar.Children.Add(writeButton, 3, 0);

            // ---------- filter chips ----------
            var filters = new StackLayout { Orientation = StackOrientation.Horizontal, Spacing = 6, Padding = new Thickness(8, 6, 8, 2) };
            foreach (var (f, text) in new[] { (Filter.All, "All"), (Filter.Modified, "Pending"), (Filter.Favourites, "★ Favourites"), (Filter.Suggested, "💡 Suggested") })
            {
                var b = new Button { Text = text, FontSize = 14, HeightRequest = 40, CornerRadius = 20, Padding = new Thickness(14, 0), TextColor = Color.White, TextTransform = TextTransform.None };
                var captured = f;
                b.Clicked += (s, e) =>
                {
                    if (captured == Filter.All && filter == Filter.All)
                        currentFolder = null; // tapping All again goes back to the folder list
                    filter = captured;
                    ApplyFilter();
                };
                filterButtons[f] = b;
                filters.Children.Add(b);
            }

            // ---------- list ----------
            list = new CollectionView
            {
                SelectionMode = SelectionMode.Single,
                ItemTemplate = new ParamRowSelector { ParamTemplate = new DataTemplate(BuildRow), FolderTemplate = new DataTemplate(BuildFolderRow) },
                BackgroundColor = Bg
            };
            list.SelectionChanged += (s, e) =>
            {
                var selected = e.CurrentSelection?.FirstOrDefault();
                if (selected is FolderItem folder)
                {
                    list.SelectedItem = null;
                    OpenFolder(folder.Folder);
                }
                else if (selected is ParamItem item)
                {
                    OpenEditor(item);
                    list.SelectedItem = null;
                }
            };

            emptyLabel = new Label { FontSize = 16, TextColor = TextDim, Margin = new Thickness(16), IsVisible = false };

            card = new SuggestionCard();

            var upButton = new Button { Text = "‹ Folders", FontSize = 14, HeightRequest = 40, CornerRadius = 8, Padding = new Thickness(10, 0), BackgroundColor = Color.FromHex("#2B3640"), TextColor = Color.White, TextTransform = TextTransform.None, VerticalOptions = LayoutOptions.Center };
            upButton.Clicked += (s, e) => { currentFolder = null; ApplyFilter(); };
            folderTitle = new Label { FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = TextMain, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
            folderBar = new Grid { Padding = new Thickness(8, 4), ColumnSpacing = 8, IsVisible = false };
            folderBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            folderBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            folderBar.Children.Add(upButton, 0, 0);
            folderBar.Children.Add(folderTitle, 1, 0);

            var listColumn = new Grid { RowSpacing = 0 };
            listColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            listColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            listColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Star });
            listColumn.Children.Add(filters, 0, 0);
            listColumn.Children.Add(folderBar, 0, 1);
            listColumn.Children.Add(list, 0, 2);
            listColumn.Children.Add(emptyLabel, 0, 2);
            listColumn.Children.Add(card, 0, 2); // floats over the list, never over the editor

            editorHost = new ContentView { BackgroundColor = Panel, Padding = new Thickness(12, 8) };
            ShowEditorPlaceholder();

            var body = new Grid { ColumnSpacing = 0 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.55, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.45, GridUnitType.Star) });
            body.Children.Add(listColumn, 0, 0);
            body.Children.Add(new ScrollView { Content = editorHost, BackgroundColor = Panel }, 1, 0);

            var root = new Grid { RowSpacing = 0 };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Star });
            root.Children.Add(topBar, 0, 0);
            root.Children.Add(body, 0, 1);
            Content = root;

            UpdateFilterButtons();
        }

        View BuildFolderRow()
        {
            var key = new Label { FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = TextMain };
            key.SetBinding(Label.TextProperty, nameof(FolderItem.Folder));

            var title = new Label { FontSize = 14, TextColor = TextDim, LineBreakMode = LineBreakMode.TailTruncation };
            title.SetBinding(Label.TextProperty, nameof(FolderItem.Title));

            var count = new Label { FontSize = 15, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
            count.SetBinding(Label.TextProperty, nameof(FolderItem.CountText));
            count.SetBinding(Label.TextColorProperty, nameof(FolderItem.CountColor));

            var grid = new Grid { Padding = new Thickness(12, 10), ColumnSpacing = 8, MinimumHeightRequest = 56 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new StackLayout { Spacing = 0, Children = { key, title } }, 0, 0);
            grid.Children.Add(count, 1, 0);

            var line = new BoxView { HeightRequest = 1, Color = Color.FromHex("#263238") };
            return new StackLayout { Spacing = 0, Children = { grid, line } };
        }

        View BuildRow()
        {
            var name = new Label { FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = TextMain, LineBreakMode = LineBreakMode.TailTruncation };
            name.SetBinding(Label.TextProperty, nameof(ParamItem.Name));

            var star = new Label { FontSize = 16, TextColor = Color.FromHex("#FFC107"), Margin = new Thickness(4, 0, 0, 0) };
            star.SetBinding(Label.TextProperty, nameof(ParamItem.Star));

            var desc = new Label { FontSize = 13, TextColor = TextDim, LineBreakMode = LineBreakMode.TailTruncation };
            desc.SetBinding(Label.TextProperty, nameof(ParamItem.DisplayName));

            var value = new Label { FontSize = 16, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.NoWrap };
            value.SetBinding(Label.TextProperty, nameof(ParamItem.ValueText));
            value.SetBinding(Label.TextColorProperty, nameof(ParamItem.ValueColor));

            var grid = new Grid { Padding = new Thickness(12, 8), ColumnSpacing = 8, RowSpacing = 0, MinimumHeightRequest = 52 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            grid.Children.Add(new StackLayout { Orientation = StackOrientation.Horizontal, Spacing = 0, Children = { name, star } }, 0, 0);
            grid.Children.Add(desc, 0, 1);
            grid.Children.Add(value, 1, 0);
            Grid.SetRowSpan(value, 2);
            grid.SetBinding(VisualElement.BackgroundColorProperty, nameof(ParamItem.RowColor));

            var line = new BoxView { HeightRequest = 1, Color = Color.FromHex("#263238") };

            return new StackLayout { Spacing = 0, Children = { grid, line } };
        }

        // ================= loading =================

        protected override void OnAppearing()
        {
            base.OnAppearing();
            visible = true;
            LoadIfChanged();

            // pick up parameters that are still downloading, and connects/disconnects
            if (!timerRunning)
            {
                timerRunning = true;
                Device.StartTimer(TimeSpan.FromSeconds(2), () =>
                {
                    if (!visible)
                    {
                        timerRunning = false;
                        return false;
                    }

                    if (!writing)
                    {
                        try
                        {
                            LoadIfChanged(false);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine("ParamsPage refresh: " + ex);
                        }
                    }

                    return true;
                });
            }
        }

        protected override void OnDisappearing()
        {
            visible = false;
            base.OnDisappearing();
        }

        static string VehicleType()
        {
            try
            {
                return MainV2.comPort.MAV.cs.firmware.ToString();
            }
            catch
            {
                return "ArduPlane";
            }
        }

        void LoadIfChanged(bool refreshWhenSame = true)
        {
            int count = 0;
            string sysid = "";
            try
            {
                if (MainV2.comPort?.BaseStream != null && MainV2.comPort.BaseStream.IsOpen)
                {
                    count = MainV2.comPort.MAV.param.Count;
                    sysid = MainV2.comPort.MAV.sysid + "/" + MainV2.comPort.MAV.compid;
                }
            }
            catch
            {
            }

            if (count == loadedCount && sysid == loadedSysid)
            {
                if (refreshWhenSame)
                {
                    RefreshValues();
                    ApplyFilter();
                }
                return;
            }

            var editingName = editing?.Name;

            loadedCount = count;
            loadedSysid = sysid;
            Load();

            // keep the editor on the same parameter after a reload
            if (editingName != null && byName.TryGetValue(editingName, out var again))
                OpenEditor(again);
            else if (editingName != null)
                ShowEditorPlaceholder();
        }

        void Load()
        {
            var pendingBefore = items.Where(i => i.Pending.HasValue).ToDictionary(i => i.Name, i => i.Pending.Value);

            items.Clear();
            byName.Clear();

            if (loadedCount <= 0)
            {
                ApplyFilter();
                return;
            }

            MAVLink.MAVLinkParam[] snapshot;
            try
            {
                snapshot = MainV2.comPort.MAV.param.ToArray();
            }
            catch
            {
                snapshot = new MAVLink.MAVLinkParam[0];
            }

            var folderOf = ParamFolders.Assign(snapshot.Where(a => !string.IsNullOrEmpty(a.Name)).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase));

            foreach (var p in snapshot.OrderBy(a => a.Name, ParamFolders.NaturalComparer.Instance))
            {
                if (string.IsNullOrEmpty(p.Name) || byName.ContainsKey(p.Name))
                    continue;

                var item = new ParamItem
                {
                    Name = p.Name,
                    IsInteger = p.Type != MAVLink.MAV_PARAM_TYPE.REAL32 && p.Type != MAVLink.MAV_PARAM_TYPE.REAL64,
                    Value = p.Value,
                    Favourite = favourites.Contains(p.Name),
                    Folder = folderOf.TryGetValue(p.Name, out var fo) ? fo : "OTHER"
                };
                if (pendingBefore.TryGetValue(p.Name, out var pend))
                    item.Pending = pend;

                items.Add(item);
                byName[p.Name] = item;
            }

            ApplyFilter();

            // display names come from the parameter metadata; fill them in without blocking the list
            var vehicle = VehicleType();
            var work = items.ToList();
            Task.Run(() =>
            {
                foreach (var item in work)
                {
                    string dn = "";
                    try
                    {
                        dn = ParameterMetaDataRepository.GetParameterMetaData(item.Name, ParameterMetaDataConstants.DisplayName, vehicle);
                    }
                    catch
                    {
                    }

                    if (!string.IsNullOrEmpty(dn))
                    {
                        var captured = dn;
                        Device.BeginInvokeOnMainThread(() => item.DisplayName = captured);
                    }
                }
            });
        }

        void RefreshValues()
        {
            try
            {
                var param = MainV2.comPort.MAV.param;
                foreach (var item in items)
                {
                    if (param.ContainsKey(item.Name))
                    {
                        var v = param[item.Name].Value;
                        if (v != item.Value)
                            item.Value = v;
                    }
                }
            }
            catch
            {
            }
        }

        // ================= filtering =================

        /// <summary>
        /// Called from the suggestion card: show this parameter and open it in the editor.
        /// </summary>
        public void ShowParameter(string name)
        {
            LoadIfChanged();
            filter = Filter.All;
            search.Text = name;
            ApplyFilter();

            if (byName.TryGetValue(name, out var item))
                OpenEditor(item);
        }

        void ApplyFilter()
        {
            UpdateFilterButtons();

            if (loadedCount <= 0)
            {
                list.ItemsSource = null;
                emptyLabel.Text = "No parameters loaded. Connect on Field Check first; parameters download after connecting.";
                emptyLabel.IsVisible = true;
                UpdateWriteButton();
                return;
            }

            IEnumerable<ParamItem> q = items;

            switch (filter)
            {
                case Filter.Modified:
                    q = q.Where(i => i.Pending.HasValue);
                    break;
                case Filter.Favourites:
                    q = q.Where(i => i.Favourite);
                    break;
                case Filter.Suggested:
                    var s = SuggestionCard.Current;
                    if (s == null)
                    {
                        q = Enumerable.Empty<ParamItem>();
                    }
                    else
                    {
                        var names = new HashSet<string>(PreArmSuggestions.ResolveParams(s.Params, items.Select(i => i.Name), 50), StringComparer.OrdinalIgnoreCase);
                        q = q.Where(i => names.Contains(i.Name));
                    }
                    break;
            }

            var terms = (search.Text ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length > 0)
            {
                q = q.Where(i => terms.All(t =>
                    i.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    i.DisplayName.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0));
            }

            var browsing = filter == Filter.All && terms.Length == 0;

            if (browsing && currentFolder == null)
            {
                // folder list
                var folders = items
                    .GroupBy(i => i.Folder)
                    .Select(g => new FolderItem
                    {
                        Folder = g.Key,
                        Title = g.Key == "OTHER" ? "Everything else" : ParamFolders.TitleOf(g.Key),
                        Count = g.Count(),
                        PendingCount = g.Count(i => i.Pending.HasValue)
                    })
                    .OrderBy(f => f.Folder == "OTHER" ? 1 : 0)
                    .ThenBy(f => f.Folder, StringComparer.Ordinal)
                    .ToList();

                folderBar.IsVisible = false;
                list.ItemsSource = folders;
                emptyLabel.IsVisible = folders.Count == 0;
                emptyLabel.Text = "No parameters.";
                UpdateWriteButton();
                return;
            }

            if (browsing)
            {
                var folderKey = currentFolder;
                q = q.Where(i => i.Folder == folderKey);
                var title = ParamFolders.TitleOf(folderKey);
                folderTitle.Text = folderKey + (title.Length > 0 ? " · " + title : "");
                folderBar.IsVisible = true;
            }
            else
            {
                folderBar.IsVisible = false;
            }

            var result = q.ToList();
            list.ItemsSource = result;

            emptyLabel.IsVisible = result.Count == 0;
            if (result.Count == 0)
            {
                switch (filter)
                {
                    case Filter.Modified: emptyLabel.Text = "No pending changes. Tap a parameter to change it."; break;
                    case Filter.Favourites: emptyLabel.Text = "No favourites yet. Open a parameter and tap ☆ to add it."; break;
                    case Filter.Suggested: emptyLabel.Text = SuggestionCard.Current == null ? "No suggestion open. Tap a PreArm failure on Field Check first." : "None of the suggested parameters exist on this vehicle."; break;
                    default: emptyLabel.Text = "No parameters match the search."; break;
                }
            }

            UpdateWriteButton();
        }

        void OpenFolder(string folder)
        {
            currentFolder = folder;
            ApplyFilter();
            try
            {
                list.ScrollTo(0, position: ScrollToPosition.Start, animate: false);
            }
            catch
            {
            }
        }

        protected override bool OnBackButtonPressed()
        {
            // Android back steps out of a folder before leaving the page
            if (filter == Filter.All && string.IsNullOrWhiteSpace(search.Text) && currentFolder != null)
            {
                currentFolder = null;
                ApplyFilter();
                return true;
            }
            return base.OnBackButtonPressed();
        }

        void UpdateFilterButtons()
        {
            foreach (var kv in filterButtons)
                kv.Value.BackgroundColor = kv.Key == filter ? Accent : Color.FromHex("#2B3640");

            var pendingCount = items.Count(i => i.Pending.HasValue);
            filterButtons[Filter.Modified].Text = pendingCount > 0 ? $"Pending ({pendingCount})" : "Pending";
        }

        void UpdateWriteButton()
        {
            var n = items.Count(i => i.Pending.HasValue);
            writeButton.Text = writing ? "Writing…" : n > 0 ? $"Write ({n})" : "Write";
            writeButton.IsEnabled = n > 0 && !writing;
            writeButton.BackgroundColor = n > 0 ? Good : Color.FromHex("#37474F");
        }

        // ================= editor =================

        void ShowEditorPlaceholder()
        {
            editing = null;
            editorHost.Content = new Label
            {
                Text = "Tap a parameter to see what it does and change it.\n\nChanges are staged (highlighted) until you press Write.",
                FontSize = 16,
                TextColor = TextDim,
                Margin = new Thickness(0, 20, 0, 0)
            };
        }

        void OpenEditor(ParamItem item)
        {
            editing = item;
            var vehicle = VehicleType();

            string Meta(string key)
            {
                try
                {
                    return ParameterMetaDataRepository.GetParameterMetaData(item.Name, key, vehicle) ?? "";
                }
                catch
                {
                    return "";
                }
            }

            var displayName = Meta(ParameterMetaDataConstants.DisplayName);
            var description = Meta(ParameterMetaDataConstants.Description);
            var units = Meta(ParameterMetaDataConstants.Units);

            double min = 0, max = 0, inc = 0;
            bool hasRange = false, hasInc = false, reboot = false;
            List<KeyValuePair<int, string>> options = new List<KeyValuePair<int, string>>();
            List<KeyValuePair<int, string>> bits = new List<KeyValuePair<int, string>>();
            try { hasRange = ParameterMetaDataRepository.GetParameterRange(item.Name, ref min, ref max, vehicle); } catch { }
            try { hasInc = ParameterMetaDataRepository.GetParameterIncrement(item.Name, ref inc, vehicle) && inc > 0; } catch { }
            try { reboot = ParameterMetaDataRepository.GetParameterRebootRequired(item.Name, vehicle); } catch { }
            try { options = ParameterMetaDataRepository.GetParameterOptionsInt(item.Name, vehicle) ?? options; } catch { }
            try { bits = ParameterMetaDataRepository.GetParameterBitMaskInt(item.Name, vehicle) ?? bits; } catch { }

            var stack = new StackLayout { Spacing = 8 };

            // header
            var starButton = new Button { Text = item.Favourite ? "★" : "☆", FontSize = 22, WidthRequest = 48, HeightRequest = 48, Padding = 0, BackgroundColor = Color.Transparent, TextColor = Color.FromHex("#FFC107") };
            starButton.Clicked += (s, e) =>
            {
                item.Favourite = !item.Favourite;
                if (item.Favourite) favourites.Add(item.Name); else favourites.Remove(item.Name);
                Preferences.Set(FavouritesKey, string.Join(",", favourites));
                starButton.Text = item.Favourite ? "★" : "☆";
                if (filter == Filter.Favourites) ApplyFilter();
            };

            var header = new Grid { ColumnSpacing = 4 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new StackLayout
            {
                Spacing = 0,
                Children =
                {
                    new Label { Text = item.Name, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Color.White },
                    new Label { Text = displayName, FontSize = 15, TextColor = TextDim, IsVisible = displayName.Length > 0 }
                }
            }, 0, 0);
            header.Children.Add(starButton, 1, 0);
            stack.Children.Add(header);

            if (description.Length > 0)
                stack.Children.Add(new Label { Text = description, FontSize = 15, TextColor = TextMain });

            var facts = new List<string>();
            facts.Add("On the plane: " + Format(item.Value, item.IsInteger) + (units.Length > 0 ? " " + units : ""));
            if (hasRange) facts.Add($"Range: {Format(min, item.IsInteger)} to {Format(max, item.IsInteger)}");
            if (reboot) facts.Add("⟲ Needs a reboot to take effect");
            stack.Children.Add(new Label { Text = string.Join("\n", facts), FontSize = 14, TextColor = TextDim });

            // the new value being edited; starts from the pending value if there is one
            double working = item.Pending ?? item.Value;
            var warning = new Label { FontSize = 14, TextColor = Color.FromHex("#FF8A80"), IsVisible = false };

            void Validate()
            {
                if (hasRange && (working < min || working > max))
                {
                    warning.Text = $"Outside the documented range ({Format(min, item.IsInteger)} to {Format(max, item.IsInteger)}).";
                    warning.IsVisible = true;
                }
                else
                {
                    warning.IsVisible = false;
                }
            }

            stack.Children.Add(new Label { Text = "NEW VALUE", FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = TextDim, Margin = new Thickness(0, 6, 0, 0) });

            if (options.Count > 0 && bits.Count == 0)
            {
                // option list
                var labels = options.Select(o => $"{o.Key}: {o.Value}").ToList();
                var picker = new Picker { Title = "Choose", FontSize = 16, TextColor = TextMain, TitleColor = TextDim, BackgroundColor = Bg, ItemsSource = labels };
                var index = options.FindIndex(o => o.Key == (int)Math.Round(working));
                if (index >= 0)
                    picker.SelectedIndex = index;
                else
                    stack.Children.Add(new Label { Text = $"Current value {Format(working, item.IsInteger)} isn't in the list.", FontSize = 14, TextColor = TextDim });
                picker.SelectedIndexChanged += (s, e) =>
                {
                    if (picker.SelectedIndex >= 0)
                        working = options[picker.SelectedIndex].Key;
                    Validate();
                };
                stack.Children.Add(picker);
            }
            else if (bits.Count > 0)
            {
                // bitmask: one checkbox per bit
                var valueLabel = new Label { FontSize = 14, TextColor = TextDim };
                void ShowBits() => valueLabel.Text = "Value: " + Format(working, true);
                ShowBits();

                foreach (var bit in bits)
                {
                    if (bit.Key < 0 || bit.Key > 31)
                        continue;
                    long mask = 1L << bit.Key;
                    var check = new CheckBox { IsChecked = (((long)Math.Round(working)) & mask) != 0, Color = Color.FromHex("#4FC3F7"), VerticalOptions = LayoutOptions.Center };
                    var text = new Label { Text = bit.Value, FontSize = 16, TextColor = TextMain, VerticalOptions = LayoutOptions.Center };
                    var row = new StackLayout { Orientation = StackOrientation.Horizontal, Spacing = 4, Children = { check, text } };
                    var tap = new TapGestureRecognizer();
                    tap.Tapped += (s, e) => check.IsChecked = !check.IsChecked;
                    text.GestureRecognizers.Add(tap);
                    check.CheckedChanged += (s, e) =>
                    {
                        var v = (long)Math.Round(working);
                        v = e.Value ? (v | mask) : (v & ~mask);
                        working = v;
                        ShowBits();
                        Validate();
                    };
                    stack.Children.Add(row);
                }

                stack.Children.Add(valueLabel);
            }
            else
            {
                // number with step buttons
                double step = hasInc ? inc : item.IsInteger ? 1 : StepFor(working);
                var entry = new Entry
                {
                    Text = Format(working, item.IsInteger),
                    Keyboard = Keyboard.Numeric,
                    FontSize = 20,
                    TextColor = Color.White,
                    BackgroundColor = Bg,
                    HorizontalTextAlignment = TextAlignment.Center
                };
                entry.TextChanged += (s, e) =>
                {
                    if (TryParse(entry.Text, out var v))
                    {
                        working = v;
                        Validate();
                    }
                };

                var minus = StepButton("−");
                var plus = StepButton("+");
                minus.Clicked += (s, e) => { working = Round(working - step, step); entry.Text = Format(working, item.IsInteger); };
                plus.Clicked += (s, e) => { working = Round(working + step, step); entry.Text = Format(working, item.IsInteger); };

                var numberRow = new Grid { ColumnSpacing = 6 };
                numberRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                numberRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
                numberRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                numberRow.Children.Add(minus, 0, 0);
                numberRow.Children.Add(entry, 1, 0);
                numberRow.Children.Add(plus, 2, 0);
                stack.Children.Add(numberRow);
                stack.Children.Add(new Label { Text = "Step " + Format(step, false) + (units.Length > 0 ? " " + units : ""), FontSize = 13, TextColor = TextDim });
            }

            stack.Children.Add(warning);
            Validate();

            // actions
            var stage = new Button { Text = "Stage change", FontSize = 16, FontAttributes = FontAttributes.Bold, HeightRequest = 48, CornerRadius = 8, BackgroundColor = Accent, TextColor = Color.White };
            stage.Clicked += (s, e) =>
            {
                if (Math.Abs(working - item.Value) < 1e-7)
                    item.Pending = null;
                else
                    item.Pending = working;
                UpdateFilterButtons();
                UpdateWriteButton();
                if (filter == Filter.Modified) ApplyFilter();
                OpenEditor(item);
            };

            var revert = new Button { Text = "Undo", FontSize = 16, HeightRequest = 48, CornerRadius = 8, BackgroundColor = Color.FromHex("#37474F"), TextColor = Color.White, IsEnabled = item.Pending.HasValue };
            revert.Clicked += (s, e) =>
            {
                item.Pending = null;
                UpdateFilterButtons();
                UpdateWriteButton();
                if (filter == Filter.Modified) ApplyFilter();
                OpenEditor(item);
            };

            var actions = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            actions.Children.Add(stage, 0, 0);
            actions.Children.Add(revert, 1, 0);
            stack.Children.Add(actions);

            if (item.Pending.HasValue)
                stack.Children.Add(new Label { Text = $"Staged: {Format(item.Value, item.IsInteger)} → {Format(item.Pending.Value, item.IsInteger)}. Press Write to send it to the plane.", FontSize = 14, TextColor = Color.FromHex("#FFD54F") });

            editorHost.Content = stack;
        }

        // ================= writing =================

        async Task WritePending()
        {
            var changes = items.Where(i => i.Pending.HasValue).ToList();
            if (changes.Count == 0 || writing)
                return;

            if (MainV2.comPort?.BaseStream == null || !MainV2.comPort.BaseStream.IsOpen)
            {
                await DisplayAlert("Not connected", "Connect to the plane on Field Check first.", "OK");
                return;
            }

            var lines = changes.Take(15).Select(i => $"{i.Name}: {Format(i.Value, i.IsInteger)} → {Format(i.Pending.Value, i.IsInteger)}").ToList();
            if (changes.Count > 15)
                lines.Add($"…and {changes.Count - 15} more");

            var ok = await DisplayAlert($"Write {changes.Count} parameter{(changes.Count == 1 ? "" : "s")}?", string.Join("\n", lines), "Write", "Cancel");
            if (!ok)
                return;

            writing = true;
            UpdateWriteButton();

            var vehicle = VehicleType();
            var failed = new List<string>();
            var needsReboot = false;

            var work = changes.Select(i => (item: i, value: i.Pending.Value)).ToList();
            await Task.Run(() =>
            {
                foreach (var (item, value) in work)
                {
                    try
                    {
                        if (!MainV2.comPort.setParam(item.Name, value))
                        {
                            failed.Add(item.Name);
                            continue;
                        }

                        try
                        {
                            if (ParameterMetaDataRepository.GetParameterRebootRequired(item.Name, vehicle))
                                needsReboot = true;
                        }
                        catch
                        {
                        }

                        Device.BeginInvokeOnMainThread(() =>
                        {
                            item.Value = value;
                            item.Pending = null;
                        });
                    }
                    catch
                    {
                        failed.Add(item.Name);
                    }
                }
            });

            writing = false;
            RefreshValues();
            UpdateFilterButtons();
            ApplyFilter();
            if (editing != null)
                OpenEditor(editing);

            if (failed.Count > 0)
                await DisplayAlert("Some writes failed", "These parameters weren't accepted (still highlighted):\n" + string.Join("\n", failed), "OK");
            else
                await DisplayAlert("Saved", $"{work.Count} parameter{(work.Count == 1 ? "" : "s")} written to the plane.", "OK");

            if (needsReboot)
                await OfferReboot();
        }

        async Task OfferReboot()
        {
            bool armed = false;
            try { armed = MainV2.comPort.MAV.cs.armed; } catch { }

            if (armed)
            {
                await DisplayAlert("Reboot required", "Some changes need a reboot, but the plane is armed. Disarm and reboot it before flying.", "OK");
                return;
            }

            var reboot = await DisplayAlert("Reboot required", "Some changes only take effect after the flight controller reboots. Reboot it now? You'll need to reconnect afterwards.", "Reboot", "Later");
            if (!reboot)
                return;

            await Task.Run(() =>
            {
                try
                {
                    MainV2.comPort.doReboot(false, true);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("ParamsPage reboot: " + ex);
                }
            });
        }

        // ================= helpers =================

        public static string Format(double v, bool isInteger)
        {
            if (isInteger)
                return Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
            return ((float)v).ToString("0.######", CultureInfo.InvariantCulture);
        }

        static bool TryParse(string text, out double value)
        {
            return double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        static double StepFor(double v)
        {
            var a = Math.Abs(v);
            if (a >= 100) return 1;
            if (a >= 10) return 0.1;
            if (a >= 1) return 0.01;
            return 0.001;
        }

        static double Round(double v, double step)
        {
            if (step <= 0)
                return v;
            return Math.Round(v / step) * step;
        }

        static Button SmallButton(string text)
        {
            return new Button { Text = text, FontSize = 20, WidthRequest = 48, HeightRequest = 48, Padding = 0, CornerRadius = 8, BackgroundColor = Color.FromHex("#2B3640"), TextColor = Color.White, VerticalOptions = LayoutOptions.Center };
        }

        static Button StepButton(string text)
        {
            return new Button { Text = text, FontSize = 24, WidthRequest = 64, HeightRequest = 52, Padding = 0, CornerRadius = 8, BackgroundColor = Color.FromHex("#2B3640"), TextColor = Color.White };
        }
    }
}
