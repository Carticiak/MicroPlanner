using Xamarin.Forms;
using Color = Xamarin.Forms.Color;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// Mission Planner's "Burnt Kermit" theme (BurntKermit.mpsystheme) for the native MicroPlanner screens:
    /// charcoal backgrounds, white text, and green gradient buttons with dark green text.
    /// </summary>
    public static class Theme
    {
        // from BurntKermit.mpsystheme
        public static readonly Color Bg = Color.FromHex("#262728");          // BGColor
        public static readonly Color Control = Color.FromHex("#434445");     // ControlBGColor / BGColorTextBox
        public static readonly Color Text = Color.White;                     // TextColor
        public static readonly Color ButtonText = Color.FromHex("#405704");  // ButtonTextColor
        public static readonly Color ButtonTop = Color.FromHex("#94C11F");   // ButBG
        public static readonly Color ButtonBottom = Color.FromHex("#CDE296");// ButBGBot
        public static readonly Color Green = Color.FromHex("#668B1A");       // ProgressBarColorTop
        public static readonly Color GreenLight = Color.FromHex("#94C11F");  // BannerColor2
        public static readonly Color Disabled = Color.FromHex("#962B3A03");  // ColorNotEnabled (alpha 150)

        // derived for the phone layout
        public static readonly Color Panel = Color.FromHex("#323334");
        public static readonly Color Line = Color.FromHex("#3A3B3C");
        public static readonly Color TextDim = Color.FromHex("#B4B4B4");
        public static readonly Color Muted = Color.FromHex("#5A5B5C");

        // status colours stay red/amber so failures read at a glance
        public static readonly Color Bad = Color.FromHex("#C62828");
        public static readonly Color BadText = Color.FromHex("#FF6E6E");
        public static readonly Color BadRow = Color.FromHex("#4A2222");
        public static readonly Color Warn = Color.FromHex("#E0A000");
        public static readonly Color Pending = Color.FromHex("#E6D36E");
        public static readonly Color PendingRow = Color.FromHex("#3B3F1E");

        static Brush greenBrush;

        static Brush GreenBrush => greenBrush ?? (greenBrush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(ButtonTop, 0f),
                new GradientStop(ButtonBottom, 1f)
            },
            new Point(0, 0), new Point(0, 1)));

        /// <summary>
        /// The Mission Planner green button look.
        /// </summary>
        public static void Primary(Button b)
        {
            b.Background = GreenBrush;
            b.TextColor = ButtonText;
            b.BorderColor = ButtonTop;
            b.BorderWidth = 1;
        }

        /// <summary>
        /// A grey secondary button.
        /// </summary>
        public static void Secondary(Button b)
        {
            b.Background = new SolidColorBrush(Control);
            b.TextColor = Text;
            b.BorderWidth = 0;
        }

        public static void Solid(Button b, Color background, Color text)
        {
            b.Background = new SolidColorBrush(background);
            b.TextColor = text;
            b.BorderWidth = 0;
        }
    }
}
