# LMS View for Windows

A Windows desktop client for **LearningX 2.0** (Canvas-based) learning management systems used by many universities in Korea.
It gathers courses, to-dos, attendance, lecture videos, grades, announcements and the inbox into one native app, and ships with a built-in **MCP server** so AI agents can work with your LMS through the app.

Built with WinUI 3 (Windows App SDK 1.6) and .NET 8.

> This is an unofficial project. It is not affiliated with or endorsed by Instructure (Canvas), Xinics (LearningX) or any university.

## Features

- **One-time sign-in** – pick your school from the official LearningX school list and sign in to the LMS once in the in-app browser. The app creates a Canvas API token and connects LearningX automatically. Manual token entry is still available as an advanced option.
- **Dashboard** – upcoming deadlines, missing submissions, new announcements, attendance rate and per-course summaries.
- **Courses** – announcements, assignments, quizzes, discussions (with replies), modules, files and grades.
- **Attendance & lecture videos** – per-week attendance status, lectures you still need to watch, a built-in player (0.75–2×, full screen, picture-in-picture) and video downloads.
- **Calendar & inbox** – calendar view, `.ics` export / `webcal://` subscription, and the Canvas inbox.
- **Notifications** – deadline reminders, new announcements and grades, late/absent attendance changes, and sign-out alerts.
- **Tray icon** – keep running in the notification area after closing the window; click the icon to see upcoming deadlines. Optional start with Windows.
- **Themes** – light/dark, accent colour, background image, and shareable `.lvtheme` theme files.
- **Languages** – 한국어, English, 日本語, 简体中文 (Settings → General → Language).
- **MCP server** – 41 tools (courses, deadlines, announcements, quizzes, discussions, attendance, grades, files, lecture videos and more) over stdio, using the token and session already registered in the app.

## Download

Prebuilt files are available on the [Releases](../../releases) page.

| File | Description |
|---|---|
| `LMSView_<version>_x64.msix` | Installer package (Start menu entry, start-with-Windows, `.lvtheme` file association) |
| `LMSView_Dev.cer` | Self-signed certificate used to sign the MSIX |
| `LMSView-<version>-win-x64.zip` | Portable build – extract and run `LMSView.exe` |

**Requirements:** Windows 10 version 1809 or later (x64) and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (preinstalled on Windows 11).
The portable ZIP also needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0).

### Installing the MSIX

The package is signed with a self-signed certificate, so trust it once from an **administrator** PowerShell:

```powershell
Import-Certificate -FilePath .\LMSView_Dev.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage -Path .\LMSView_1.1.1.0_x64.msix
```

Uninstall with `Get-AppxPackage LMSView | Remove-AppxPackage`.

## Building from source

Requirements: Windows 10/11 and the .NET 8 SDK.

```powershell
dotnet build -c Debug -p:Platform=x64                              # development
dotnet publish -c Release -p:Platform=x64 -o publish\win-x64       # portable build (copy the whole folder)
```

`LMSView.exe` runs without a package. The same executable acts as the MCP server when started with `--mcp`.

### Building the MSIX package

The package must be signed with a code-signing certificate whose subject matches `Publisher` in `Package.appxmanifest` (`CN=LMS View Dev`).
To create a self-signed one (files only, no certificate store changes):

```powershell
$dir = "signing"; New-Item -ItemType Directory -Force $dir | Out-Null
$rsa = [System.Security.Cryptography.RSA]::Create(3072)
$req = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new("CN=LMS View Dev", $rsa, "SHA256", [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
$req.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false, $false, 0, $true))
$req.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new("DigitalSignature", $true))
$eku = [System.Security.Cryptography.OidCollection]::new(); [void]$eku.Add([System.Security.Cryptography.Oid]::new("1.3.6.1.5.5.7.3.3"))
$req.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($eku, $false))
$cert = $req.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddYears(3))
[IO.File]::WriteAllBytes("$dir\LMSView_Dev.pfx", $cert.Export("Pfx"))
[IO.File]::WriteAllBytes("$dir\LMSView_Dev.cer", $cert.Export("Cert"))
```

Then build the package:

```powershell
dotnet publish -c Release -p:Platform=x64 -p:RuntimeIdentifier=win-x64 -p:WindowsPackageType=MSIX -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=true -p:PackageCertificateKeyFile=signing\LMSView_Dev.pfx -p:AppxPackageDir=AppPackages\ -p:AppxBundle=Never -p:UapAppxPackageBuildMode=SideloadOnly
```

The result is `AppPackages\LMSView.WinUI_<version>_x64_Test\LMSView.WinUI_<version>_x64.msix`.
When bumping the version, update both `Identity Version` in `Package.appxmanifest` and `<Version>` in the `.csproj`.
The `signing/` folder is ignored by git – never commit the `.pfx` (private key).

## MCP server

Settings → **Agents** shows the exact command and executable path for your installation, and can add the server to Claude Desktop for you.

```powershell
# Claude Code
claude mcp add learningx --scope user -- "C:\path\to\LMSView.exe" --mcp
```

For other MCP clients: command `LMSView.exe`, argument `--mcp`, transport `stdio`.
With the MSIX package, use the execution alias `%LOCALAPPDATA%\Microsoft\WindowsApps\lmsview.exe`.
If the app is not running, the MCP server starts it when a tool needs a window (sign-in, video player).

## Data and privacy

All data stays on your PC under `%LOCALAPPDATA%\LearningXViewer`:

| Item | Location |
|---|---|
| Tokens | `credentials.dat`, encrypted with Windows DPAPI (current user only) |
| Settings | `settings.json` (shared by the app and the MCP server) |
| In-app browser sign-in data | `WebView2\` |
| Offline cache | `Cache\` |

The app talks only to your school's LMS, LearningX and lecture-content servers, and fetches the public LearningX school list.
Signing out deletes the saved tokens, cache and browser sign-in data, and resets all settings (downloaded files are kept).
Set the `LMSVIEW_DATA_DIR` environment variable to use a different data folder (e.g. for a portable setup).

## Project layout

| Folder | Contents |
|---|---|
| `Core/` | LMS / LearningX API client, models, app state, localisation, settings |
| `MCP/` | MCP server (JSON-RPC over stdio) and tools |
| `Views/` | Pages and windows |
| `UI/` | Shared controls, theme, tray icon, HTML view |
| `Strings/` | UI translations (`en`, `ja`, `zh`; Korean is the source language) |
| `Assets/` | Icons and package images |

## License

[MIT](LICENSE)
