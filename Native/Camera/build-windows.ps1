$ErrorActionPreference = 'Stop'
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install the Visual Studio C++ desktop workload.' }
Import-Module "$vs\Common7\Tools\Microsoft.VisualStudio.DevShell.dll"
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
$target = Join-Path $PSScriptRoot '../../Assets/Plugins/NijirankCamera/Windows/x86_64'
New-Item -ItemType Directory -Path $target -Force | Out-Null
$build = Join-Path $env:TEMP 'nijirank-camera'
New-Item -ItemType Directory -Path $build -Force | Out-Null
Push-Location $build
try {
    cl.exe /nologo /O2 /W4 /EHsc /std:c++17 /MT /LD "$PSScriptRoot/windows.cpp" /link mfplat.lib mfuuid.lib mf.lib mfreadwrite.lib ole32.lib /OUT:nijirank_camera.dll
    if ($LASTEXITCODE) { throw 'Camera plugin build failed' }
    Copy-Item -LiteralPath 'nijirank_camera.dll' -Destination $target -Force
} finally { Pop-Location }
