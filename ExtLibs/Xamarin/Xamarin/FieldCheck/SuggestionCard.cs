using System;
using System.Collections.Generic;
using System.Linq;
using MissionPlanner;
using Xamarin.Forms;
using Color = Xamarin.Forms.Color;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// Floating card at the bottom of the screen with the suggestion for the PreArm failure the user tapped.
    /// The current suggestion is shared (static), so any page that hosts a card shows the same one —
    /// it stays put while the user moves to the parameter page.
    /// </summary>
    public class SuggestionCard : ContentView
    {
        public static PreArmSuggestion Current { get; private set; }
        public static event EventHandler CurrentChanged;

        /// <summary>
        /// Raised when the user taps a related parameter on the card. The parameter page subscribes to this.
        /// </summary>
        public static event EventHandler<string> ParameterTapped;

        static bool collapsed;

        public static void Show(PreArmSuggestion suggestion)
        {
            Current = suggestion;
            collapsed = false;
            CurrentChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void Dismiss()
        {
            Current = null;
            CurrentChanged?.Invoke(null, EventArgs.Empty);
        }

        readonly Label title;
        readonly Label message;
        readonly Label advice;
        readonly Label paramsHeader;
        readonly FlexLayout paramChips;
        readonly Button collapseButton;
        readonly StackLayout body;

        public SuggestionCard()
        {
            VerticalOptions = LayoutOptions.End;
            HorizontalOptions = LayoutOptions.Fill;
            Margin = new Thickness(8, 0, 8, 8);
            IsVisible = false;

            title = new Label { FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = Color.White, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
            message = new Label { FontSize = 14, FontAttributes = FontAttributes.Italic, TextColor = Color.FromHex("#FFB4A9") };
            advice = new Label { FontSize = 16, TextColor = Color.White };
            paramsHeader = new Label { Text = "Related parameters (check these on the parameter page):", FontSize = 13, TextColor = Color.FromHex("#B0BEC5") };
            paramChips = new FlexLayout { Wrap = FlexWrap.Wrap, Direction = FlexDirection.Row, AlignItems = FlexAlignItems.Start };

            collapseButton = new Button { Text = "▾", FontSize = 18, WidthRequest = 48, HeightRequest = 44, Padding = 0, BackgroundColor = Color.Transparent, TextColor = Color.White };
            collapseButton.Clicked += (s, e) => { collapsed = !collapsed; Refresh(); };

            var close = new Button { Text = "✕", FontSize = 18, WidthRequest = 48, HeightRequest = 44, Padding = 0, BackgroundColor = Color.Transparent, TextColor = Color.White };
            close.Clicked += (s, e) => Dismiss();

            var header = new Grid { ColumnSpacing = 4 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(title, 0, 0);
            header.Children.Add(collapseButton, 1, 0);
            header.Children.Add(close, 2, 0);

            body = new StackLayout { Spacing = 6, Children = { message, advice, paramsHeader, paramChips } };

            Content = new Frame
            {
                BackgroundColor = Color.FromHex("#E6263238"),
                BorderColor = Color.FromHex("#FFC107"),
                CornerRadius = 12,
                Padding = new Thickness(12, 4, 4, 10),
                HasShadow = true,
                Content = new StackLayout { Spacing = 2, Children = { header, body } }
            };

            CurrentChanged += OnCurrentChanged;
            Refresh();
        }

        void OnCurrentChanged(object sender, EventArgs e)
        {
            Device.BeginInvokeOnMainThread(Refresh);
        }

        public void Refresh()
        {
            var s = Current;
            IsVisible = s != null;
            if (s == null)
                return;

            title.Text = "💡 " + s.Title;
            collapseButton.Text = collapsed ? "▴" : "▾";
            body.IsVisible = !collapsed;

            message.Text = "\"" + s.Message + "\"";
            advice.Text = s.Advice;

            IEnumerable<string> available = null;
            try
            {
                var param = MainV2.comPort?.MAV?.param;
                if (param != null && param.Count > 0)
                    available = param.Keys.ToList();
            }
            catch
            {
            }

            // keep the card short enough to leave the screen usable
            var resolved = PreArmSuggestions.ResolveParams(s.Params, available).Take(10).ToList();

            paramChips.Children.Clear();
            foreach (var name in resolved)
            {
                var chip = new Button
                {
                    Text = name,
                    FontSize = 14,
                    HeightRequest = 40,
                    Padding = new Thickness(10, 0),
                    Margin = new Thickness(0, 0, 6, 6),
                    CornerRadius = 20,
                    BackgroundColor = Color.FromHex("#37474F"),
                    TextColor = Color.White,
                    TextTransform = TextTransform.None
                };
                var captured = name;
                chip.Clicked += (o, e) => ParameterTapped?.Invoke(this, captured);
                paramChips.Children.Add(chip);
            }

            paramsHeader.IsVisible = resolved.Count > 0;
        }
    }
}
