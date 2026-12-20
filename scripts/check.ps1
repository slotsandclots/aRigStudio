# Windows: builds the editor, runs the engine tests, then runs the app's own regression check.
# Run from anywhere:  powershell -ExecutionPolicy Bypass -File scripts\check.ps1
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'

dotnet test Engine.Tests/aRigStudio.Engine.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw 'Engine tests failed' }

dotnet publish Studio/aRigStudio.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o Desktop
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

Push-Location Studio
try {
    Remove-Item checks -Recurse -Force -ErrorAction SilentlyContinue
    $p = Start-Process -FilePath ..\Desktop\aRigStudio.exe -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
    $result = if (Test-Path checks/result.txt) { (Get-Content checks/result.txt -Raw).Trim() } else { 'MISSING' }
    Write-Host "In-app check: $result (exit code $($p.ExitCode))"
    if ($result -ne 'PASS' -or $p.ExitCode -ne 0) {
        if (Test-Path checks/error.txt) { Get-Content checks/error.txt }
        throw 'In-app check failed'
    }
    # The same program with no window: run a list of instructions and expect its picture sheet.
    Copy-Item ..\Docs\examples\mira-longer-hair.txt checks\no-mouse.txt
    $run = Start-Process -FilePath ..\Desktop\aRigStudio.exe -ArgumentList 'run', 'checks\no-mouse.txt' -WindowStyle Hidden -Wait -PassThru
    if (Test-Path checks/no-mouse.txt.log.txt) { Get-Content checks/no-mouse.txt.log.txt }
    if ($run.ExitCode -ne 0 -or -not (Test-Path checks/mira-after.png)) { throw 'No-mouse mode failed' }
    Write-Host 'Rendered screenshots and exported files are in Studio/checks.'
} finally { Pop-Location }
