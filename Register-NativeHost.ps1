$ErrorActionPreference = 'Stop'
$installRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$extensionPath = Join-Path $installRoot 'BrowserExtension'
$hostPath = Join-Path $installRoot 'NativeHost\Shigaflow.NativeHost.exe'
$appPath = Join-Path $installRoot 'App\Shigaflow.exe'
$manifestPath = Join-Path $installRoot 'NativeHost\com.shigaflow.host.json'

if (!(Test-Path (Join-Path $extensionPath 'manifest.json'))) { throw "Extension manifest not found: $extensionPath" }
if (!(Test-Path $hostPath)) { throw "Native host executable not found: $hostPath" }
if (!(Test-Path $appPath)) { throw "Shigaflow executable not found: $appPath" }

# The extension has a fixed ID (it comes from the "key" in BrowserExtension\manifest.json): nothing to copy or paste.
$extensionId = 'bighlonfdhdjnodgbehmmihcdhhgacko'

Write-Host 'The only manual step is loading the extension once:'
Write-Host '  Chrome / Edge / Brave / Vivaldi: open the extensions page (chrome://extensions or edge://extensions),'
Write-Host '  turn on Developer mode, click Load unpacked and select:'
Write-Host "        $extensionPath"
Write-Host ''

Set-Content -LiteralPath (Join-Path $installRoot 'NativeHost\app-path.txt') -Value $appPath -Encoding UTF8
$nativeManifest = [ordered]@{
    name = 'com.shigaflow.host'
    description = 'Shigaflow native messaging host'
    path = $hostPath
    type = 'stdio'
    allowed_origins = @("chrome-extension://$extensionId/")
} | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($manifestPath, $nativeManifest, [System.Text.UTF8Encoding]::new($false))

$regKeys = @(
    'HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.shigaflow.host',
    'HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.shigaflow.host'
)
# Other Chromium browsers, when they have been used on this account.
$optional = @('Google\Chrome Beta','Google\Chrome SxS','Microsoft\Edge Beta','Microsoft\Edge Dev','Microsoft\Edge SxS','BraveSoftware\Brave-Browser','Vivaldi','Chromium','Opera Software')
foreach ($browser in $optional) {
    if (Test-Path "HKCU:\Software\$browser") { $regKeys += "HKCU:\Software\$browser\NativeMessagingHosts\com.shigaflow.host" }
}
foreach ($key in $regKeys) {
    New-Item -Path $key -Force | Out-Null
    Set-ItemProperty -Path $key -Name '(default)' -Value $manifestPath
}

# Remove the registration left by older versions of this app (browser host name from before the rename).
$legacyHostName = "com.nightdownload.host"
foreach ($legacyKey in @("HKCU:\Software\Google\Chrome\NativeMessagingHosts\$legacyHostName", "HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\$legacyHostName")) {
  if (Test-Path $legacyKey) { Remove-Item -Path $legacyKey -Recurse -Force }
}
$legacyManifest = Join-Path $env:LOCALAPPDATA "NightDownload\NativeHost\$legacyHostName.json"
if (Test-Path $legacyManifest) { Remove-Item -LiteralPath $legacyManifest -Force }

Write-Host ''
Write-Host 'Native host registration completed (Chrome, Edge and other Chromium browsers found on this account).'
Write-Host 'Shigaflow also does this by itself every time it starts. Completely exit and reopen the browser before testing.'
Read-Host 'Press Enter to close'
