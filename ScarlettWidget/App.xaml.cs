using Microsoft.Gaming.XboxGameBar;
using System;
using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace ScarlettWidget
{
    /// <summary>
    /// Scarlett's Game Bar widget: the device Command Center (performance, metrics, display, controller, system).
    /// Game Bar starts it through the ms-gamebarwidget protocol.
    /// </summary>
    sealed partial class App : Application
    {
        private XboxGameBarWidget _widget;

        public App()
        {
            InitializeComponent();
            UnhandledException += (s, e) => Log.Write("CRASH " + e.Exception);
            Log.Write("App started " + Log.Since());
        }

        protected override void OnActivated(IActivatedEventArgs args)
        {
            Log.Write("OnActivated " + Log.Since() + " kind=" + args.Kind + " " + (args as IProtocolActivatedEventArgs)?.Uri);
            if (args.Kind != ActivationKind.Protocol) return;
            var protocol = (IProtocolActivatedEventArgs)args;
            if (!protocol.Uri.Scheme.Equals("ms-gamebarwidget", StringComparison.OrdinalIgnoreCase)) return;
            if (!(args is XboxGameBarWidgetActivatedEventArgs widgetArgs)) { Log.Write("not widget args: " + args.GetType()); return; }
            Log.Write("widget activation launch=" + widgetArgs.IsLaunchActivation + " ext=" + widgetArgs.AppExtensionId);
            if (!widgetArgs.IsLaunchActivation) return;

            var frame = new Frame();
            Window.Current.Content = frame;
            _widget = new XboxGameBarWidget(widgetArgs, Window.Current.CoreWindow, frame);
            frame.Navigate(typeof(MainPage), _widget);
            Window.Current.Closed += (s, e) => _widget = null;
            Window.Current.Activate();
            Log.Write("widget window activated " + Log.Since());
        }

        /// <summary>Started outside Game Bar (e.g. from Start): just say where it lives.</summary>
        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            var frame = new Frame();
            Window.Current.Content = frame;
            frame.Navigate(typeof(MainPage), null);
            Window.Current.Activate();
        }
    }
}
