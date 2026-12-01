$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_HOME = Join-Path $PWD '.publisher/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $PWD '.publisher/nuget'
    dotnet build Publisher.Windows/Publisher.Windows.csproj -c Release --disable-build-servers -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Échec de compilation Windows.' }
    $publisherFixtureRoot = Join-Path $PWD ('.publisher/tests-' + [guid]::NewGuid().ToString('N'))
    dotnet run --project Publisher.Tests/Publisher.Tests.csproj -c Release -p:NuGetAudit=false -- $publisherFixtureRoot
    if ($LASTEXITCODE -ne 0) { throw 'Échec des vérifications moteur.' }
    $smoke = Start-Process -FilePath './Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe' -ArgumentList '--smoke-test' -WindowStyle Hidden -PassThru -Wait
    if ($smoke.ExitCode -ne 0) { throw "Échec du lancement de l'interface." }
    $publisherUiSession = Join-Path $publisherFixtureRoot 'ui-session.json'
    $workflow = Start-Process -FilePath './Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe' -ArgumentList '--smoke-test','--session',('"' + $publisherUiSession + '"') -WindowStyle Hidden -PassThru -Wait
    if ($workflow.ExitCode -ne 0) { throw "Échec du parcours graphique analyse/rapport/préparation." }
    foreach ($publisherScale in @(125, 150, 175, 200, 250)) {
        $publisherScaleDirectory = Join-Path $publisherFixtureRoot ('ui-scale-' + $publisherScale)
        New-Item -ItemType Directory -Path $publisherScaleDirectory | Out-Null
        $publisherScaledSession = Get-Content -LiteralPath $publisherUiSession -Raw | ConvertFrom-Json
        $publisherScaledSession.outputRoot = Join-Path $publisherScaleDirectory 'package'
        $publisherScaledSessionFile = Join-Path $publisherScaleDirectory 'ui-session.json'
        $publisherScaledSession | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $publisherScaledSessionFile -Encoding UTF8
        Copy-Item -LiteralPath (Join-Path $publisherFixtureRoot 'steam-maintenance-ui-receipt.json') -Destination $publisherScaleDirectory
        $publisherScaledUi = Start-Process -FilePath './Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe' -ArgumentList '--smoke-test','--ui-scale',$publisherScale,'--session',('"' + $publisherScaledSessionFile + '"') -WindowStyle Hidden -PassThru -Wait
        if ($publisherScaledUi.ExitCode -ne 0) { throw "Échec du parcours graphique à $publisherScale %." }
        Write-Output "Parcours graphique validé à $publisherScale %."
    }
    git diff --check
    if ($LASTEXITCODE -ne 0) { throw 'Diff invalide.' }
} finally { Pop-Location }
