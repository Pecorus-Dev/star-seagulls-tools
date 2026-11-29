$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_HOME = Join-Path $PWD '.publisher/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $PWD '.publisher/nuget'
    dotnet build publisher/Publisher.Windows/Publisher.Windows.csproj -c Release --disable-build-servers -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Échec de compilation Windows.' }
    $publisherFixtureRoot = Join-Path $PWD ('.publisher/tests-' + [guid]::NewGuid().ToString('N'))
    dotnet run --project publisher/Publisher.Tests/Publisher.Tests.csproj -c Release -p:NuGetAudit=false -- $publisherFixtureRoot
    if ($LASTEXITCODE -ne 0) { throw 'Échec des vérifications moteur.' }
    $smoke = Start-Process -FilePath './publisher/Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe' -ArgumentList '--smoke-test' -WindowStyle Hidden -PassThru -Wait
    if ($smoke.ExitCode -ne 0) { throw "Échec du lancement de l'interface." }
    $publisherUiSession = Join-Path $publisherFixtureRoot 'ui-session.json'
    $workflow = Start-Process -FilePath './publisher/Publisher.Windows/bin/Release/net8.0-windows/Publisher.Windows.exe' -ArgumentList '--smoke-test','--session',('"' + $publisherUiSession + '"') -WindowStyle Hidden -PassThru -Wait
    if ($workflow.ExitCode -ne 0) { throw "Échec du parcours graphique analyse/rapport/préparation." }
    git diff --check
    if ($LASTEXITCODE -ne 0) { throw 'Diff invalide.' }
} finally { Pop-Location }
