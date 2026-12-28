param([string]$GameDir = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Slay the Spire 2",
    [string]$OutputDir = (Join-Path $PSScriptRoot 'dist/CombatStatistics'))
$ErrorActionPreference = 'Stop'
$lib = Join-Path $GameDir 'data_sts2_windows_x86_64'
$release = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $GameDir 'release_info.json') | ConvertFrom-Json
$manifestPath = Join-Path $PSScriptRoot 'CombatStatistics.json'
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath $manifestPath | ConvertFrom-Json
Write-Host "Building against Slay the Spire 2 $($release.version)"
$gameVersion = $null
if ($manifest.min_game_version -and [version]::TryParse(($release.version -replace '^v',''), [ref]$gameVersion) -and
    $gameVersion -lt [version]($manifest.min_game_version -replace '^v','')) {
    Write-Warning "Game version $($release.version) is below the minimum $($manifest.min_game_version) declared in CombatStatistics.json."
}
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
New-Item -ItemType Directory -Path $out -Force | Out-Null
if ((Get-Command dotnet -ErrorAction SilentlyContinue) -and (& dotnet --list-sdks | Where-Object { $_ -match '^(9|[1-9][0-9])\.' })) {
    & dotnet build "$PSScriptRoot/CombatStatistics.csproj" -c Release "-p:GameDir=$GameDir" -o $out
} else {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -property installationPath
    $compiler = Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
    $refs = @(Get-ChildItem -LiteralPath $lib -Filter 'System*.dll' | Where-Object Name -NotLike '*.Native.dll' | ForEach-Object { "/r:$($_.FullName)" })
    $refs += @('sts2','GodotSharp','0Harmony','mscorlib','netstandard') | ForEach-Object { '/r:' + (Join-Path $lib ($_+'.dll')) }
    $sources = Get-ChildItem -LiteralPath "$PSScriptRoot/src" -Recurse -Filter '*.cs'
    $fontResources = @('SourceHanSansCN-Regular.otf','SourceHanSansTW-Regular.otf','Courgette-Regular.ttf') |
        ForEach-Object { "/resource:$PSScriptRoot/assets/fonts/$_,CombatStatistics.Fonts.$_" }
    $languageResources = Get-ChildItem -LiteralPath "$PSScriptRoot/assets/localization" -File -Filter '*.json' |
        ForEach-Object { "/resource:$($_.FullName),CombatStatistics.Localization.$($_.Name)" }
    $inputResources = Get-ChildItem -LiteralPath "$PSScriptRoot/assets/input-prompts" -File |
        Where-Object { $_.Extension -eq '.svg' -or $_.Name -eq 'License.txt' } |
        ForEach-Object { "/resource:$($_.FullName),CombatStatistics.InputPrompts.$($_.Name)" }
    $metricFolder = "$PSScriptRoot/assets/metric-icons"
    $metricResources = foreach ($style in 'color','flat','line') {
        Get-ChildItem -LiteralPath "$metricFolder/$style" -File -Filter '*.svg' |
            ForEach-Object { "/resource:$($_.FullName),CombatStatistics.Metrics.$style.$($_.Name)" }
    }
    $response = [IO.Path]::GetTempFileName()
    try {
        $arguments = @('/nologo','/nostdlib','/langversion:latest','/nullable:enable','/optimize+','/deterministic',
            '/target:library',"/out:$out/CombatStatistics.dll") + $fontResources + $languageResources + $inputResources + $metricResources + $refs + $sources.FullName
        [IO.File]::WriteAllLines($response, [string[]]($arguments | ForEach-Object { '"' + $_ + '"' }), [Text.UTF8Encoding]::new($true))
        & $compiler /noconfig "@$response"
    } finally { Remove-Item -LiteralPath $response }
}
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
Copy-Item -LiteralPath $manifestPath -Destination $out -Force
Copy-Item -LiteralPath "$PSScriptRoot/assets/fonts/OFL.txt","$PSScriptRoot/assets/fonts/Courgette-OFL.txt" -Destination $out -Force
Write-Host "Built $out"
