// Console licensing flow, for CLI, headless and server programs.
//
// The same decisions as the graphical dialog, printed instead of shown.
// Mirrors clients/python/licensing/console.py, including its wording.

using System;
using System.Collections.Generic;
using System.IO;

namespace LicenseKit
{
    /// <summary>Options parsed out of the command line by <see cref="ConsoleFlow"/>.</summary>
    public sealed class LicensingOptions
    {
        public string Key;
        public string Email;
        public string OfflineResponse;
        public bool OfflineChallenge;
        public bool Deactivate;
        public bool Status;

        public bool Any
        {
            get
            {
                return Key != null || Email != null || OfflineResponse != null
                    || OfflineChallenge || Deactivate || Status;
            }
        }
    }

    public static class ConsoleFlow
    {
        /// <summary>
        /// Pull the licensing flags out of <paramref name="args"/>.
        /// Anything else is returned untouched, so the host program still sees
        /// exactly the arguments it expects.
        /// </summary>
        public static LicensingOptions ExtractFlags(string[] args, out string[] remaining)
        {
            var options = new LicensingOptions();
            var rest = new List<string>();

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                var needsValue = arg == "--activate" || arg == "--email" || arg == "--offline-activate";
                if (needsValue)
                {
                    if (i + 1 >= args.Length)
                        throw new ArgumentException("error: " + arg + " needs a value");
                    var value = args[i + 1];
                    if (arg == "--activate") options.Key = value;
                    else if (arg == "--email") options.Email = value;
                    else options.OfflineResponse = value;
                    i++;
                }
                else if (arg == "--offline-challenge") options.OfflineChallenge = true;
                else if (arg == "--deactivate") options.Deactivate = true;
                else if (arg == "--licence-status" || arg == "--license-status") options.Status = true;
                else rest.Add(arg);
            }

            remaining = rest.ToArray();
            return options;
        }

        public static string HelpText()
        {
            return
                "Licensing options:\n" +
                "  --activate KEY --email ADDR   activate this machine\n" +
                "  --offline-challenge           print the code for offline activation\n" +
                "                                (needs --activate and --email)\n" +
                "  --offline-activate RESPONSE   apply the response you were sent\n" +
                "  --deactivate                  release this machine's activation slot\n" +
                "  --license-status              print the current licence state\n";
        }

        /// <summary>
        /// Act on the licensing flags. Returns an exit code, or null to carry on.
        /// </summary>
        public static int? HandleFlags(LicenseClient client, string productName,
                                       LicensingOptions options, string supportEmail,
                                       TextWriter output = null)
        {
            var write = output ?? Console.Out;

            if (options.Status)
            {
                var status = client.Check();
                switch (status.State)
                {
                    case LicenseState.Licensed:
                        write.WriteLine("licensed" + (status.InGrace
                            ? " (not confirmed with the server recently)" : ""));
                        break;
                    case LicenseState.Trial:
                        write.WriteLine("trial, " + status.DaysLeft + " day(s) left");
                        break;
                    case LicenseState.TrialExpired:
                        write.WriteLine("trial expired (" + status.Reason + ")");
                        break;
                    default:
                        write.WriteLine("not licensed (" + status.Reason + ")");
                        break;
                }
                return 0;
            }

            if (options.Deactivate)
            {
                if (client.Deactivate())
                {
                    write.WriteLine("This machine's activation slot has been released.");
                    return 0;
                }
                write.WriteLine("Could not release the slot. Is the machine online and activated?");
                return 1;
            }

            if (options.OfflineResponse != null)
            {
                if (client.OfflineActivate(options.OfflineResponse))
                {
                    write.WriteLine(Strings.Render(Strings.ActivationOk, productName));
                    return 0;
                }
                write.WriteLine(Strings.FailureFor("bad_signature", productName));
                return 1;
            }

            if (options.OfflineChallenge)
            {
                if (options.Key == null || options.Email == null)
                {
                    write.WriteLine(Strings.OfflineNeedKey);
                    return 2;
                }
                string challenge;
                try
                {
                    challenge = client.OfflineChallenge(options.Key, options.Email);
                }
                catch (InvalidOperationException exception)
                {
                    // OfflineChallenge throws with the reason code as its message.
                    write.WriteLine(Strings.FailureFor(exception.Message, productName));
                    return 1;
                }
                write.WriteLine(Strings.Render(Strings.OfflineBody, productName,
                                               "support", supportEmail));
                write.WriteLine();
                write.WriteLine(challenge);
                write.WriteLine();
                return 0;
            }

            if (options.Key != null || options.Email != null)
            {
                if (options.Key == null || options.Email == null)
                {
                    write.WriteLine("error: --activate and --email must be used together");
                    return 2;
                }
                if (client.Activate(options.Key, options.Email))
                {
                    write.WriteLine(Strings.Render(Strings.ActivationOk, productName));
                    return 0;
                }
                var result = LicenseVerifier.Verify(options.Key, client.Config.PublicKey,
                                                    client.Config.ProductCode, options.Email);
                write.WriteLine(Strings.FailureFor(result.Valid ? "no_slots" : result.Reason,
                                                   productName));
                return 1;
            }

            return null;
        }

        /// <summary>
        /// The startup check, printed. Returns an exit code when the program
        /// must stop. Call as early as possible, before heavy initialisation.
        /// </summary>
        public static int? Gate(LicenseClient client, string productName,
                                string productUrl, string repositoryUrl, string supportEmail,
                                bool quiet = false, TextWriter output = null)
        {
            var write = output ?? Console.Error;
            var status = client.Check();

            if (status.State == LicenseState.Licensed)
            {
                if (status.InGrace && !quiet)
                    write.WriteLine(Strings.Render(Strings.GraceNotice, productName));
                return null;
            }

            if (status.State == LicenseState.Trial)
            {
                if (!quiet)
                    write.WriteLine(productName + ": " +
                                    Strings.TrialHintFor(status.DaysLeft, productName));
                return null;
            }

            write.WriteLine();
            write.WriteLine(Strings.Render(Strings.ExpiredHeadline, productName));
            write.WriteLine();
            if (status.Reason != null && status.Reason != "elapsed")
            {
                write.WriteLine(Strings.FailureFor(status.Reason, productName));
                write.WriteLine();
            }
            write.WriteLine(Strings.Render(Strings.ExpiredBody, productName));
            write.WriteLine();
            write.WriteLine("  Buy a licence:  " + productUrl);
            write.WriteLine("  Source code:    " + repositoryUrl);
            write.WriteLine("  Support:        " + supportEmail);
            write.WriteLine();
            write.WriteLine(HelpText());
            return 1;
        }
    }
}
