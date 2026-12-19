using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xamarin.Essentials;
using Xamarin.Forms;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// While one of MicroPlanner's phone screens is showing, Mission Planner's desktop message boxes would open
    /// on the hidden WinForms view and silently wait for a tap. This shows them as normal Android dialogs instead.
    /// </summary>
    public static class NativeDialogs
    {
        static readonly object sync = new object();
        static int visibleScreens;
        static DateTime quietConnectErrorsUntil = DateTime.MinValue;

        /// <summary>
        /// Field Check reports a cancelled or timed-out connect itself, so Mission Planner's own
        /// "Can not establish a connection" message is skipped for a few seconds.
        /// </summary>
        public static void QuietConnectErrors()
        {
            quietConnectErrorsUntil = DateTime.Now.AddSeconds(10);
        }

        // MessageBoxButtons / DialogResult values used by Mission Planner (same numbering as WinForms)
        const int OK = 0, OKCancel = 1, AbortRetryIgnore = 2, YesNoCancel = 3, YesNo = 4, RetryCancel = 5;
        const int ResOK = 1, ResCancel = 2, ResAbort = 3, ResRetry = 4, ResYes = 6, ResNo = 7;

        static readonly Regex Markup = new Regex(@"\[link;[^;\]]*;([^\]]*)\]", RegexOptions.IgnoreCase);

        public static void Install()
        {
            MissionPlanner.Program.MessageBoxOverride = Show;
        }

        public static void ScreenAppeared()
        {
            lock (sync) visibleScreens++;
        }

        public static void ScreenDisappeared()
        {
            lock (sync) visibleScreens = Math.Max(0, visibleScreens - 1);
        }

        static bool Active
        {
            get { lock (sync) return visibleScreens > 0; }
        }

        static int? Show(string text, string caption, int buttons)
        {
            if (!Active || MainPage.Instance == null)
                return null; // the full Mission Planner view is showing: use its own dialog

            if (DateTime.Now < quietConnectErrorsUntil && (text ?? "").StartsWith("Can not establish a connection", StringComparison.OrdinalIgnoreCase))
                return ResOK;

            var message = Markup.Replace(text ?? "", "$1");
            var title = string.IsNullOrWhiteSpace(caption) ? "Mission Planner" : caption;

            // plain notices: show and carry on without blocking Mission Planner
            if (buttons == OK || MainThread.IsMainThread)
            {
                Device.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        await MainPage.Instance.DisplayAlert(title, message, "OK");
                    }
                    catch
                    {
                    }
                });
                return buttons == YesNo || buttons == YesNoCancel ? ResNo : buttons == OKCancel || buttons == RetryCancel ? ResCancel : ResOK;
            }

            // questions: Mission Planner's thread waits for the answer (it isn't the screen's thread)
            var answer = new TaskCompletionSource<int>();
            Device.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    switch (buttons)
                    {
                        case OKCancel:
                            answer.TrySetResult(await MainPage.Instance.DisplayAlert(title, message, "OK", "Cancel") ? ResOK : ResCancel);
                            break;
                        case RetryCancel:
                            answer.TrySetResult(await MainPage.Instance.DisplayAlert(title, message, "Retry", "Cancel") ? ResRetry : ResCancel);
                            break;
                        case AbortRetryIgnore:
                            answer.TrySetResult(await MainPage.Instance.DisplayAlert(title, message, "Retry", "Abort") ? ResRetry : ResAbort);
                            break;
                        default: // YesNo, YesNoCancel
                            answer.TrySetResult(await MainPage.Instance.DisplayAlert(title, message, "Yes", "No") ? ResYes : ResNo);
                            break;
                    }
                }
                catch
                {
                    answer.TrySetResult(buttons == OKCancel || buttons == RetryCancel ? ResCancel : ResNo);
                }
            });

            // never hang Mission Planner forever on an unanswered dialog
            if (answer.Task.Wait(TimeSpan.FromMinutes(5)))
                return answer.Task.Result;
            return buttons == OKCancel || buttons == RetryCancel ? ResCancel : ResNo;
        }
    }
}
