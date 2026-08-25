using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Nyx_Appbar
{
    /// <summary>
    /// Interaktionslogik für "App.xaml"
    /// </summary>
    public partial class App : Application
    {
        /// <summary>Days left in the trial, or null. The window title shows it.</summary>
        public static string TrialHint { get; private set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            // Licensing first, before any window is created.
            string[] remaining;
            int? licensing = LicenseKit.Gate.HandleLicensingFlags(e.Args, out remaining);
            if (licensing.HasValue)
            {
                // Not Shutdown(): StartupUri still constructs the main window
                // after this returns, and answering --license-status must not
                // dock an appbar to the top of the screen.
                Environment.Exit(licensing.Value);
            }

            var entitlement = LicenseKit.GuiGate.Run();
            if (!entitlement.MayRun)
            {
                Environment.Exit(1);
            }
            TrialHint = entitlement.Hint;

            base.OnStartup(e);
        }
    }
}
