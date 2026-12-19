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
                winFormsPage = Detail as GCSViews.WinForms;
                winFormsPage?.EnsureStarted();
                fieldCheckPage = new GCSViews.FieldCheck.FieldCheckPage();
                Detail = fieldCheckPage;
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

        private void MenuItem_OnClicked(object sender, EventArgs e)
        {
            Test.Radio?.Toggle();
        }
    }
}