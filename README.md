# Nyx Newsbar

A news ticker that docks itself to the top edge of the screen as a Windows
appbar, so it stays visible without covering anything. A settings window
manages the feed sources and a details window opens a story.

Windows only. WPF on .NET Framework 4.7.2.

## Building

Visual Studio restores the referenced packages (`packages.config`) and builds
the project unaided. Without Visual Studio:

```bash
LicenseKit/tools/fetch-bouncycastle.sh packages
LicenseKit/tools/build-net-framework.sh "Nyx Appbar.csproj"
```

That script exists because the dotnet CLI does not import the XAML build
targets for a legacy WPF project on its own.

## Licensing

Nyx Newsbar has a **7-day free trial**. It starts on first run — no
registration, no account, no network connection needed. While it runs, the
remaining days appear in the window title. When the trial ends, the program
asks for a licence key and will not start without one.

- **Buy a licence:** <https://decipher2k.com/tools/nyx-newsbar.html>
- A key is issued to one email address and covers up to three machines.
  Activate with the same address you bought it with — the key on its own is not
  enough.
- After activation the program runs offline. It revalidates in the background
  and keeps working for weeks if the licence server cannot be reached, so a
  connection problem never locks you out.

The same operations are available from the command line:

```bash
"Nyx Appbar.exe" --activate <KEY> --email <ADDRESS>
"Nyx Appbar.exe" --license-status
"Nyx Appbar.exe" --deactivate          # release this machine's slot
```

On a machine with no internet access, add `--offline-challenge` to the activate
command and it prints a code instead of contacting the server. Send that code
to <info@bitgrund.de> and paste the response back with `--offline-activate
<RESPONSE>`. The same flow sits behind the "Offline activation" link in the
dialog.

The trial record is signed with an HMAC and kept in two places, so deleting the
configuration folder or winding the clock back does not grant a second trial.
To be plain about it: this deters casual reuse. It is not copy protection.

The code in `licensing` is vendored from LicenseKit — change it there and
re-vendor, not here.
