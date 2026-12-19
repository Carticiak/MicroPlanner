using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using log4net;
using MissionPlanner.Controls;
using Xamarin.Essentials;
using Xamarin.Forms;
using Xamarin.Forms.PlatformConfiguration;
using Xamarin.Forms.Xaml;

namespace Xamarin
{
    [XamlCompilation(XamlCompilationOptions.Compile)]
    public partial class MainPage : MasterDetailPage
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        public static MainPage Instance;

        // MicroPlanner keeps one instance of these pages: Mission Planner's WinForms view must not be rebuilt,
        // and Field Check keeps its state while the user visits other pages.
        private GCSViews.WinForms winFormsPage;
        private GCSViews.FieldCheck.FieldCheckPage fieldCheckPage;
        private GCSViews.FieldCheck.ParamsPage paramsPage;
        private GCSViews.FieldCheck.VitalsPage vitalsPage;

        protected override bool OnBackButtonPressed()
        {
            var ret = base.OnBackButtonPressed();

            if (ret)
                return ret;

            Device.BeginInvokeOnMainThread(async () =>
            {
                var result = await DisplayAlert("", "Would you like to exit from application?", "Yes", "No");
                if (result)
                {
                    if (Device.OS == TargetPlatform.Android)
                    {
                        System.Diagnostics.Process.GetCurrentProcess().CloseMainWindow();
                    }
                    else if (Device.OS == TargetPlatform.iOS)
                    {
                        System.Diagnostics.Process.GetCurrentProcess().CloseMainWindow();
                        //System.Environment.Exit(0);
                    }
                    else
                    {
                        System.Diagnostics.Process.GetCurrentProcess().CloseMainWindow();
                    }
                }
            });

            return true;
        }

        public MainPage()
        {
            Instance = this;

            InitializeComponent();

            MasterBehavior = MasterBehavior.Popover;
            IsPresented = false;

            // MicroPlanner: start Mission Planner in the background, then open on Field Check
            try
            {
                // Mission Planner's pop-ups appear as Android dialogs while a phone screen is showing
                GCSViews.FieldCheck.NativeDialogs.Install();

                winFormsPage = Detail as GCSViews.WinForms;
                winFormsPage?.EnsureStarted();
                fieldCheckPage = new GCSViews.FieldCheck.FieldCheckPage();
                Detail = fieldCheckPage;

                // tapping a parameter on the suggestion card opens it on the parameter page
                GCSViews.FieldCheck.SuggestionCard.ParameterTapped += (s, name) => ShowParameters(name);
            }
            catch (Exception ex)
            {
                log.Error("Field Check start failed, staying on the WinForms view", ex);
            }

            try
            {
                // fails on OSX
                DeviceDisplay.KeepScreenOn = true;
            }
            catch
            {

            }

            try
            {
                MasterPage.ListView.ItemSelected += ListView_ItemSelected;

                TaskScheduler.UnobservedTaskException += TaskSchedulerOnUnobservedTaskException;
            } catch
            {

            }
        }

        private void TaskSchedulerOnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs exception)
        {
            log.Info(string.Format("{0} ",
                string.IsNullOrEmpty(exception.Exception.StackTrace)
                    ? exception.ToString()
                    : exception.Exception.StackTrace));
        }

        private void CurrentDomainOnUnhandledException(object sender, UnhandledExceptionEventArgs exception)
        {
            log.Info(string.Format("{0} ",
                string.IsNullOrEmpty((exception.ExceptionObject as Exception).StackTrace)
                    ? exception.ToString()
                    : (exception.ExceptionObject as Exception).StackTrace));
        }

        private void ListView_ItemSelected(object sender, SelectedItemChangedEventArgs e)
        {
            var item = e.SelectedItem as MasterDetailPage1MenuItem;
            if (item == null)
                return;

            var page = GetPage(item.TargetType);
            page.Title = item.Title;

            try
            {
                if (Detail is IDeactivate && Detail != page)
                    ((IDeactivate) Detail).Deactivate();
            }
            catch
            {
            }

            Detail = page;
            IsPresented = false;

            try
            {
                if (page is IActivate)
                    ((IActivate) page).Activate();
            }
            catch
            {
            }

            //MasterPage.ListView.SelectedItem = null;
        }

        private Page GetPage(Type type)
        {
            if (type == typeof(GCSViews.WinForms))
                return winFormsPage ?? (winFormsPage = new GCSViews.WinForms());
            if (type == typeof(GCSViews.FieldCheck.FieldCheckPage))
                return fieldCheckPage ?? (fieldCheckPage = new GCSViews.FieldCheck.FieldCheckPage());
            if (type == typeof(GCSViews.FieldCheck.ParamsPage))
                return paramsPage ?? (paramsPage = new GCSViews.FieldCheck.ParamsPage());
            if (type == typeof(GCSViews.FieldCheck.VitalsPage))
                return vitalsPage ?? (vitalsPage = new GCSViews.FieldCheck.VitalsPage());
            return (Page) Activator.CreateInstance(type);
        }

        /// <summary>
        /// Switch to the full (scaled desktop) Mission Planner view.
        /// </summary>
        public void ShowMissionPlanner()
        {
            Device.BeginInvokeOnMainThread(() =>
            {
                var page = GetPage(typeof(GCSViews.WinForms));
                page.Title = "Mission Planner (full)";
                Detail = page;
                IsPresented = false;
            });
        }

        public void ShowVitals()
        {
            Device.BeginInvokeOnMainThread(() =>
            {
                Detail = GetPage(typeof(GCSViews.FieldCheck.VitalsPage));
                IsPresented = false;
            });
        }

        public void ShowFieldCheck()
        {
            Device.BeginInvokeOnMainThread(() =>
            {
                Detail = GetPage(typeof(GCSViews.FieldCheck.FieldCheckPage));
                IsPresented = false;
            });
        }

        /// <summary>
        /// Open the parameter page, optionally showing one parameter in the editor.
        /// </summary>
        public void ShowParameters(string name = null)
        {
            Device.BeginInvokeOnMainThread(() =>
            {
                var page = (GCSViews.FieldCheck.ParamsPage) GetPage(typeof(GCSViews.FieldCheck.ParamsPage));
                if (Detail != page)
                    Detail = page;
                IsPresented = false;
                if (!string.IsNullOrEmpty(name))
                    page.ShowParameter(name);
            });
        }

        private void MenuItem_OnClicked(object sender, EventArgs e)
        {
            Test.Radio?.Toggle();
        }
    }
}