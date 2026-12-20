<img width="1920" height="1435" alt="how to shigaflow" src="https://github.com/user-attachments/assets/12417caa-263e-4025-898e-0a3022a19285" />


# Shigaflow — Windows download manager

This ZIP contains the complete Visual Studio source for Shigaflow, including the WPF application, Chrome/Edge browser extension, Native Messaging host, and Inno Setup 6 installer definition.
The finished build are in installer Folder, already an exe File, feel free to use that, after installed, in setting, there How-to Tab, Follow it to add Browser Extension.

## Update
- Added download hover button on any video playback
- Added Audio Capture Pill
- List multi selection added
- Automatic ID Copy Paste, just add extension, relaunch browser, you good to go
- Mini Download Window for Files Download Only, Torent doesnt have mini Window
- Properly scaled to lower resolution display
- Updated Mini Window Button behaviour
- closed mini window while download hide it on try icon
- Now it need double click to open the detail window at the bottom, it annoy me whenever i want to scroll down, the bottom panel in the way
- Double click also open the mini window if doenload still on progress, none if the download already complete
- Auto hide Hover button on any video playback
  
## Bug Fix
- Deleted Torent file but the list still in the APP made disk usage spike, Fixed.
- Stuck at 'Downloading - 100%' when downloading Large File : it doesnt broken, it just Rebuilding Stage, like IDM.
  Updated status to 'Rebuilding' with Loading Bar
- when downloading lot of thing at once, all opened mini window freeze, fixed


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
After installing, Add Extention to the Browser (any chromium based).

## Troubleshooting

- If Visual Studio cannot find the target framework, install a .NET 8 SDK (or a newer SDK that supports `net8.0-windows`) and the .NET desktop development workload.
- If Chrome/Edge does not connect, confirm that the extension was loaded from the installed `%LOCALAPPDATA%\Shigaflow\BrowserExtension` folder, rerun the native-host registration, then fully restart the browser.
- If Windows SmartScreen warns about the installer, note that this project is not code-signed.

