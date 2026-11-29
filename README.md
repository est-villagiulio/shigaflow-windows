<img width="1328" height="772" alt="image" src="https://github.com/user-attachments/assets/36a3fa0a-529b-4ed1-8f47-541b545e190a" />
<img width="1907" height="906" alt="{1A59EDDC-01D6-40DC-84E6-DF203C4D91C3}" src="https://github.com/user-attachments/assets/dbf94f7b-6455-4d0c-852a-5ebf41f65acf" />
<img width="1342" height="852" alt="{46CB80A5-0EFF-4842-AF31-0D4C05B4BF00}" src="https://github.com/user-attachments/assets/96b01801-2271-49d0-9a74-f622067ec29a" />
<img width="881" height="615" alt="{8DC9F40D-37FF-4864-8E1C-F1BBC0EFB914}" src="https://github.com/user-attachments/assets/7bc7d2ce-2381-468c-ad83-32abba269c04" />




# Shigaflow — Windows download manager

This ZIP contains the complete Visual Studio source for Shigaflow, including the WPF application, Chrome/Edge browser extension, Native Messaging host, and Inno Setup 6 installer definition.
The finished build are in installer Folder, already an exe File, feel free to use that, after installed, in setting, there How-to Tab, Follow it to add Browser Extension.

## Update
- Added download hover button on any video playback
- Added Audio Capture Pill
- List multi selection added
  
## Bug Fix
- Deleted Torent file but the list still in the APP made disk usage spike, Fixed.
- Stuck at 'Downloading - 100%' when downloading Large File : it doesnt broken, it just Rebuilding Stage, like IDM.
  Updated status to 'Rebuilding' with Loading Bar


## Requirements
- Windows 10 or Windows 11, 64-bit
- Visual Studio 2022 or newer with the **.NET desktop development** workload, or the .NET 8 SDK
- Inno Setup 6 (only required to compile the installer)

## How to Compile, to made the exe file
- Install VS and INNO
- Download this repo, extract, open in VS then Run (just to made sure it works)
- close the VS, exit the app in Tray Icon
- open cmd or shell window in the extracted zip folder
- run this command 'powershell -ExecutionPolicy Bypass -File .\Build-Shigaflow-Installer.ps1'
- the exe are in installer folder

doesnt need to say, you could upload the zip into any AI Agent you use to modify it further, i made this using Claude.

The application projects target `net8.0-windows`. A newer installed .NET SDK can build this target; the .NET 8 runtime does not need to be installed on the destination PC because the release publish is self-contained.

## Browser integration setup

After installing, use **Connect Shigaflow to Chrome** from the Start Menu, or run `Register-NativeHost.ps1` from the installation folder. Follow the prompts to load the installed `BrowserExtension` folder as an unpacked extension and register its extension ID. Fully restart Chrome or Edge after registration.

Browser file capture is restricted to the extension allowlist in Settings (for example, `zip, pdf, mp4`). Unlisted or unidentified extensions are rejected by the Native Messaging host and are not added to Shigaflow. The extension intercepts supported download-link clicks before the browser's normal download flow where possible. The `downloads.onCreated` listener remains a fallback; for downloads it cannot intercept in advance, the browser may still display its own download prompt. Some sites require browser cookies, authentication, or custom request headers and may not be transferable to Shigaflow.

## Troubleshooting

- If Visual Studio cannot find the target framework, install a .NET 8 SDK (or a newer SDK that supports `net8.0-windows`) and the .NET desktop development workload.
- If Chrome/Edge does not connect, confirm that the extension was loaded from the installed `%LOCALAPPDATA%\Shigaflow\BrowserExtension` folder, rerun the native-host registration, then fully restart the browser.
- If Windows SmartScreen warns about the installer, note that this project is not code-signed.

