$ErrorActionPreference = 'Stop'
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install the Visual Studio C++ desktop workload.' }
Import-Module "$vs\Common7\Tools\Microsoft.VisualStudio.DevShell.dll"
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
$target = Join-Path $PSScriptRoot '../../Assets/Plugins/NijirankLauncher/Windows/x86_64'
New-Item -ItemType Directory -Path $target -Force | Out-Null
$build = Join-Path $env:TEMP 'nijirank-launcher'
New-Item -ItemType Directory -Path $build -Force | Out-Null
Push-Location $build
try {
    cl.exe /nologo /O2 /W4 /EHsc /std:c++17 /MT /LD "$PSScriptRoot/windows.cpp" /link shell32.lib advapi32.lib ole32.lib uuid.lib /OUT:nijirank_launcher.dll
    if ($LASTEXITCODE) { throw 'Launcher plugin build failed' }
    Copy-Item -LiteralPath 'nijirank_launcher.dll' -Destination $target -Force
} finally { Pop-Location }
