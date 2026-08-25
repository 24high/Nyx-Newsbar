// The startup gate for desktop programs: the same decision as Gate, shown in a
// dialog instead of printed.
//
// Vendored only into programs that have a UI. Server and console programs use
// Gate directly and never pull in System.Windows.Forms.

using System;

namespace LicenseKit
{
    public static class GuiGate
    {
        /// <summary>
        /// Check entitlement, showing the registration dialog when the trial is
        /// over. A successful activation lets the program carry on without a
        /// restart.
        /// </summary>
        /// <param name="allowGui">
        /// False for a headless or service start; the console flow is used then.
        /// </param>
        public static GateResult Run(bool allowGui = true)
        {
            var client = Gate.Client;
            var status = client.Check();

            if (status.State == LicenseState.Licensed || status.State == LicenseState.Trial)
                return Gate.Run();

            if (!allowGui || !Environment.UserInteractive) return Gate.Run();

            var activated = RegistrationForm.Show(
                client, LicensingConfig.ProductName, LicensingConfig.ProductUrl,
                LicensingConfig.RepositoryUrl, LicensingConfig.SupportEmail, status.Reason);

            if (activated)
            {
                var after = client.Check();
                return new GateResult { MayRun = after.MayRun, Hint = null, Status = after };
            }

            return new GateResult
            {
                MayRun = !LicensingConfig.DemoHardStop,
                Hint = null,
                Status = status,
            };
        }
    }
}
