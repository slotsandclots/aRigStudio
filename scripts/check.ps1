# Windows: builds the editor, runs the engine tests, then runs the app's own regression check.
# Run from anywhere:  powershell -ExecutionPolicy Bypass -File scripts\check.ps1
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'

dotnet test Engine.Tests/aRigStudio.Engine.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw 'Engine tests failed' }

$publishArgs = '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'
dotnet publish Studio/aRigStudio.csproj @publishArgs -o Desktop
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
    # A prop built by Blender, when Blender is installed (Blender/README.md). Without it the
    # instruction must stop with its plain "not installed" message and nothing else.
    Copy-Item ..\Docs\examples\motel-ice-machine.txt checks\prop.txt
    $prop = Start-Process -FilePath ..\Desktop\aRigStudio.exe -ArgumentList 'run', 'checks\prop.txt' -WindowStyle Hidden -Wait -PassThru
    $said = if (Test-Path checks/prop.txt.log.txt) { Get-Content checks/prop.txt.log.txt -Raw } else { '' }
    Write-Host $said
    if ($said -match 'Blender is not installed') { Write-Host 'Blender is not installed here, so the prop check was skipped.' }
    elseif ($prop.ExitCode -ne 0 -or -not (Test-Path checks/motel-ice-machine.glb) -or -not (Test-Path checks/motel-ice-machine-sheet.png)) { throw 'Blender prop build failed' }
    Write-Host 'Rendered screenshots and exported files are in Studio/checks.'
} finally { Pop-Location }

# Both resolvers walk up from the instruction file, working folder and executable.
# Use fresh packages outside the checkout so neither source files nor old builds can help.
function Test-PortableRecipes($exe, $work) {
    $package = Split-Path -Parent $exe
    foreach ($asset in 'vendor/vroid-base-female/Base_Female.vrm', 'vendor/vroid-base-female/LICENSE-NOTE.md',
                       'characters/LICENSE-NOTE.md', 'characters/celeste.json', 'characters/vesper.json',
                       'characters/nyx.json', 'characters/lyra.json', 'characters/base-male-slim.json',
                       'characters/celeste-studio.json', 'characters/vesper-studio.json',
                       'characters/nyx-studio.json', 'characters/lyra-studio.json',
                       'characters/base-male-average.json', 'characters/base-male-broad.json') {
        $source = if ($asset -eq 'characters/LICENSE-NOTE.md') { 'Studio/Characters/LICENSE-NOTE.md' } else { $asset }
        $copy = Join-Path $package $asset
        if (!(Test-Path -LiteralPath $copy -PathType Leaf) -or
            (Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $source).Hash) {
            throw "Missing or incorrect packaged asset: $copy"
        }
    }

    New-Item -ItemType Directory -Path $work | Out-Null
    $instructions = Join-Path $work 'recipes.txt'
    Set-Content -LiteralPath $instructions -Encoding ASCII -Value @(
        'recipe celeste', 'picture front celeste.png',
        'recipe vesper', 'picture front vesper.png',
        'recipe lyra', 'picture front lyra.png',
        'recipe nyx', 'picture front nyx.png'
    )
    $run = Start-Process -FilePath $exe -WorkingDirectory $work -ArgumentList 'run', 'recipes.txt' -WindowStyle Hidden -Wait -PassThru
    if (Test-Path -LiteralPath "$instructions.log.txt") { Get-Content -LiteralPath "$instructions.log.txt" }
    if ($run.ExitCode -ne 0) { throw "Portable recipe check failed for $exe (exit code $($run.ExitCode))" }
    foreach ($picture in 'celeste.png', 'vesper.png', 'lyra.png', 'nyx.png') {
        if ((Get-Item -LiteralPath (Join-Path $work $picture)).Length -eq 0) { throw "Empty $picture from $exe" }
    }
    Write-Host "Portable recipe check passed for $exe"
}

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
if ($tempRoot.StartsWith($PWD.Path + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The portable check needs a temporary folder outside the checkout.'
}
$portable = Join-Path $tempRoot ("aRigStudio-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $portable | Out-Null
try {
    dotnet publish Studio/aRigStudio.csproj @publishArgs --no-build -o "$portable\editor"
    if ($LASTEXITCODE -ne 0) { throw 'Portable editor publish failed' }
    Test-PortableRecipes "$portable\editor\aRigStudio.exe" "$portable\editor-work"

    dotnet publish Cli/aRigStudio.Cli.csproj @publishArgs -o "$portable\cli"
    if ($LASTEXITCODE -ne 0) { throw 'Portable CLI publish failed' }
    Test-PortableRecipes "$portable\cli\aRigStudio.Cli.exe" "$portable\cli-work"
} finally {
    Remove-Item -LiteralPath $portable -Recurse -Force
}
